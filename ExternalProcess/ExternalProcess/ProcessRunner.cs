using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Andy.ExternalProcess
{
    /// <summary>
    /// Runs an external process and hands back its standard-output as a live <see cref="ProcessOutputStream"/>.
    /// Optionally captures the process's standard-error (<c>showProcessOutput</c>) and includes that in exceptions.
    /// Throws <see cref="LaunchException"/> when the process cannot be launched and stream cannot be created.
    /// For everything else, exceptions are thrown out of the returned stream.
    /// </summary>
    /// <remarks>
    /// The following exceptions can be thrown:
    /// <list type="number">
    /// <item>cancellation requested by the caller, or the process exiting with the Ctrl+C exit code (it shares the console, so it gets the Ctrl+C too) - <see cref="OperationCanceledException"/>;</item>
    /// <item>timed out (<c>timeoutMs</c>), killed before stdout EOF, output unusable - <see cref="ProcessTimeoutException"/>;</item>
    /// <item>the input couldn't be read part way through - <see cref="InputSourceException"/>, with the <see cref="IOException"/> as the inner exception
    /// (any other exception from reading the input is rethrown as is). Goes before everything below: when the input fails, the process' stdin gets closed,
    /// which to the process looks like a normal end of input, so whatever it does after that is not the actual problem;</item>
    /// <item>Stdout EOF reached but the process won't exit (after a <c>exitTimeoutMs</c>) - <see cref="ProcessNotRespondingException"/>;</item>
    /// <item>process exited with a non-zero exit code - <see cref="ExecutionWithExitCodeException"/>, carrying the exit code;</item>
    /// <item>exited with <c>0</c> before data was fully written to stdin - <see cref="PrematureExitException"/>;
    /// reached only once every check above has passed, since every kill breaks the input pipe as well.</item>
    /// </list>
    /// - Disposing of the stream before the run is over results in the process to be stopped and doesn't produce an error.
    /// - Captured stderr is bounded and keeps the tail (<c>maxErrorOutputBytes</c>), draining continuously so a full pipe never stalls the process;
    /// </remarks>
    public class ProcessRunner : IIOProcessRunner, IOutputOnlyProcessRunner
    {
        private readonly int exitTimeoutMs;
        private readonly int startWaitMs;
        private readonly int timeoutMs;
        private readonly int maxErrorOutputBytes;
        private readonly bool showProcessOutput;

        private const int ExitCode_CtrlC_Windows = -1073741510;
        private const int ExitCode_CtrlC_Unix = 130; // SIGINT, reported as 128 + the signal number

        /// <summary>
        /// Unix keeps only the low byte of an exit status, so the Windows value can never turn up there.
        /// </summary>
        private static int ExitCode_CtrlC => OperatingSystem.IsWindows() ? ExitCode_CtrlC_Windows : ExitCode_CtrlC_Unix;

        /// <summary>
        /// The size <see cref="Stream.CopyTo(Stream)"/> uses by default. Why it has to be at least this big is in doc.md.
        /// </summary>
        private const int InputCopyBufferSize = 81920;

        public const int NoTimeoutValue = -1;
        public const int UnboundedErrorOutput = ErrorOutputBuffer.Unbounded;
        public const int DefaultMaxErrorOutputBytes = 64 * 1024;

        /// <summary>
        /// The process timeout is configured in seconds but applied in milliseconds; this is the one place that knows both.
        /// </summary>
        public static int TimeoutFromSeconds(int timeoutSec)
        {
            return timeoutSec == NoTimeoutValue ? NoTimeoutValue : timeoutSec * 1000;
        }

        /// <param name="timeoutMs">If a process doesn't finish within a given time (in milliseconds), it will be terminated without returning any result. <see cref="NoTimeoutValue"/> for no timeout</param>
        /// <param name="exitTimeoutMs">Time to wait (in milliseconds) for the process to exit after all of its stdout has been read. Shouldn't be a large value because most processes exit right after finishing to write to stdout.</param>
        /// <param name="startWaitMs">Time to wait (in milliseconds) before starting interacting with the process' std streams.
        /// Sometimes (depending on the speed of the computer?) it doesn't have std streams available right away, which results in "Pipe ended" error.
        /// Only applies when the process is being fed through its standard input, which is the only thing that has ever run into it.</param>
        /// <param name="maxErrorOutputBytes">How much of the process' error output to keep for reporting a failure with. Keeps the most recent data.
        /// <see cref="UnboundedErrorOutput"/> to keep all of it, at the cost of a buffer that grows with the run</param>
        /// <param name="showProcessOutput">When on, doesn't capture the process' stderror and therefore can't report errors - but the info is there for the user to see in the window.
        /// When off, captures stderr and includes in exceptions if the process fails</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxErrorOutputBytes"/> is neither positive nor <see cref="UnboundedErrorOutput"/>.</exception>
        public ProcessRunner(int timeoutMs, int exitTimeoutMs, int startWaitMs, int maxErrorOutputBytes, bool showProcessOutput)
        {
            // The buffer is only created after the process has started, which is too late to find out the size is bad
            ErrorOutputBuffer.ThrowIfInvalidSize(maxErrorOutputBytes);

            this.timeoutMs = timeoutMs;
            this.exitTimeoutMs = exitTimeoutMs;
            this.startWaitMs = startWaitMs;
            this.maxErrorOutputBytes = maxErrorOutputBytes;
            this.showProcessOutput = showProcessOutput;
        }

        /// <summary>
        /// Starts <paramref name="executableFile"/> and returns its output right away, without waiting for it to write anything.
        /// </summary>
        /// <exception cref="LaunchException">The executable couldn't be started.</exception>
        public ProcessOutputStream RunAndReadOutput(
            FileInfo executableFile,
            IEnumerable<string> arguments,
            CancellationToken cancellation = default)
        {
            var processSettings = ProcessStartInfoFactory.GetStandardProcessSettings(executableFile, arguments, showProcessOutput);

            var process = new ExternalProcess { StartInfo = processSettings };

            return GetOutputStream_WaitProcessExitInParallel(process, input: null, process.StartInfo.RedirectStandardError, cancellation);
        }

        /* The idea is:
        * -start the process
        * -start reading std streams (can't start writing/reading to/from them until the process is running)
        * -wait until the process produces the output (std-out is fully read)
        * -get process exit code and error info/ if applicable
        * 
        * In addition to this, it also listens to cancellations and for time-out, which forces the killing of the process
        */
        /// <summary>
        /// Starts <paramref name="executableFile"/> and returns its output right away, without waiting for it to write anything.
        /// Feeds <paramref name="inputData"/> to the process' standard input in the background while the caller reads its output,
        /// so that writing and reading can happen independently.
        /// </summary>
        /// <exception cref="LaunchException">The executable couldn't be started.</exception>
        public ProcessOutputStream RunAndReadOutput(
            FileInfo executableFile,
            IEnumerable<string> arguments,
            Stream inputData,
            CancellationToken cancellation = default)
        {
            if (inputData == null) throw new ArgumentNullException(nameof(inputData));

            var processSettings = ProcessStartInfoFactory.GetStandardProcessSettings(executableFile, arguments, showProcessOutput);
            processSettings.RedirectStandardInput = true;

            var process = new ExternalProcess { StartInfo = processSettings };

            return GetOutputStream_WaitProcessExitInParallel(process, inputData, process.StartInfo.RedirectStandardError, cancellation);
        }

        /// <summary>
        /// Not part of the contract: the two <see cref="RunAndReadOutput"/> overloads are. This exists so that the
        /// few behaviours no real process can be made to produce can be staged with a fake one.
        /// </summary>
        internal ProcessOutputStream GetOutputStream_WaitProcessExitInParallel(IExternalProcess process, Stream input = null, bool readStderr = false, CancellationToken cancellation = default)
        {
            try
            {
                process.Start();
            }
            catch (Exception e)
            {
                // The run never started, so nothing else will dispose of these
                input?.Dispose();
                process.Dispose();

                if (e is Win32Exception)
                    throw new LaunchException(e);

                throw;
            }

            /* Only a process being fed has ever needed this: it's writing to a process that isn't ready to receive yet that fails.
             * Draining its error stream starts here too, so the wait covers that as well.
             * A process with nothing to receive has nothing to be too early for, and waiting on it is dead time on every run. */
            if (input != null)
                Task.Delay(startWaitMs).GetAwaiter().GetResult();

            /* Error (progress) stream has to be actively read as when the buffer fills up, the process stops writing to std-out
             * (probably depends on whether stderr and stdout writes sequence or in parallel in the program).
             * The bigger the input file, the more is written to the error stream as progress report */
            CancellationTokenSource errorReadCancellation = null;
            ErrorOutputBuffer errorOutput = null;
            Task stdErrorTask = null;
            Task inputTask = null;
            InputDelivery inputDelivery = null;
            if (readStderr)
            {
                errorReadCancellation = new CancellationTokenSource();
                errorOutput = new ErrorOutputBuffer(maxErrorOutputBytes);

                /* The stream and the token are read here, not inside the background task. By the time that task's thread starts,
                 * the run may already be torn down (cancelled, or its output stream disposed of), so the process and the
                 * cancellation source are disposed of, and reading from either of them throws. */
                var errorStream = process.StandardError.BaseStream;
                var errorReadCancellationToken = errorReadCancellation.Token;
                stdErrorTask = BackgroundTask.StartBackgroundTask(() => ReadErrorOutput(errorStream, errorOutput, errorReadCancellationToken));
            }

            if (input != null)
            {
                inputDelivery = new InputDelivery();

                /* Read here for the same reason as the error stream. If reading it failed inside the task,
                 * the code that disposes of the input would never run. */
                var inputStream = process.StandardInput.BaseStream;
                inputTask = BackgroundTask.StartBackgroundTask(() => WriteToStdInAndDisposeOf(inputStream, input, inputDelivery));
            }

            //I don't need a return value, but there's no non-generic version of this
            var outputReadTaskCompletion = new TaskCompletionSource<object>();

            var processWaitTask = BackgroundTask.StartBackgroundTask(() =>
            {
                WaitForOutputRead_AndProcessExitCode(process, outputReadTaskCompletion.Task, stdErrorTask, errorOutput, cancellation, errorReadCancellation, inputTask, inputDelivery);
            });

            return new ProcessOutputStream(process.StandardOutput.BaseStream, outputReadTaskCompletion, processWaitTask);
        }

        /// <summary>
        /// Waits for output or error task to finish and processes the exit code.
        /// Also, handles cancellation and time-out.
        /// At the end, disposes of <paramref name="process"/>
        /// </summary>
        private void WaitForOutputRead_AndProcessExitCode(IExternalProcess process, Task outputReadTask, Task stdErrorTask = null, ErrorOutputBuffer errorOutput = null, CancellationToken cancellation = default, CancellationTokenSource errorReadCancellation = null, Task inputTask = null, InputDelivery inputDelivery = null)
        {
            try
            {
                //wait for reading to finish or terminate the process on time-out or cancellation
                bool timedOut;
                try
                {
                    try
                    {
                        var finishedInTime = Task.WaitAll(
                            new[] { outputReadTask },
                            timeoutMs,
                            cancellation);

                        timedOut = !finishedInTime;
                    }
                    // This gets throw by WaitAll when one of the tasks it's waiting gets cancelled
                    // When WaitAll gets cancelled (via the cancellation token), it throws OperationCancelledException
                    catch (AggregateException e)
                    {
                        // Simply to unwrap the aggregate exception
                        throw e.InnerException;
                    }
                }
                catch (OperationCanceledException)
                {
                    // When exiting/getting killed, the process (normally) sends EOF to stdout and closes all streams 
                    if (!process.HasExited)
                        process.Kill(true);

                    throw new OperationCanceledException("Process has been cancelled");
                }

                if (timedOut)
                {
                    //just in case it just finished
                    if (!process.HasExited)
                    {
                        // When exiting/getting killed, the process (normally) sends EOF to stdout and closes all streams 
                        process.Kill(true);

                        throw new ProcessTimeoutException(
                            HarvestErrorOutput(stdErrorTask, errorOutput, exitTimeoutMs),
                            isProcessOutputCaptured: errorOutput != null);
                    }
                    // The process exited before there was a chance to kill it (lucky)
                }

                // At this point, the std-out-read task is successfully finished and will not block.
                // It hasn't been cancelled, and hasn't timed-out.
                // Even if time-out had fired, it must've still finished before it got around to killing the process.

                ProcessExitCode(process, exitTimeoutMs, stdErrorTask, errorOutput, inputTask, inputDelivery);
            }
            finally
            {
                /* Disposing of a Process leaves its streams alone, deliberately, so that a consumer can go on reading
                 * one after the process is gone. Nothing else lets go of the error stream either - stdout belongs to
                 * the stream handed to the caller, and stdin to whoever finished feeding it.
                 * Asking for a stream that was never redirected throws, so only the one that was gets released. */
                errorReadCancellation?.Cancel();
                errorReadCancellation?.Dispose();

                if (errorOutput != null)
                    Release(process.StandardError);

                process.Dispose();
            }
        }

        /// <summary>
        /// A reader or writer still working on one of these ends its work on a closed stream, which it treats as the
        /// end of the line rather than a fault - by this point there is nothing left for either of them to do.
        /// </summary>
        private static void Release(IDisposable stream)
        {
            try
            {
                stream?.Dispose();
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <summary>
        /// Not using <see cref="Stream.CopyTo(Stream)"/>: both reading the input and writing to stdin throw <see cref="IOException"/>,
        /// so reading and writing have to be done in separate calls to tell which one failed.
        /// </summary>
        private static void WriteToStdInAndDisposeOf(Stream target, Stream inputData, InputDelivery delivery)
        {
            try
            {
                var buffer = new byte[InputCopyBufferSize];
                while (true)
                {
                    int count;
                    try
                    {
                        count = inputData.Read(buffer, 0, buffer.Length);
                    }
                    /* Catches everything, not just IO: this runs on a background task and nothing sees its exceptions, so it's stored and then thrown out of ProcessOutputStream.
                     * Otherwise, the run would get reported as the process' failure (e.g. PrematureExitException) */
                    catch (Exception e)
                    {
                        delivery.MarkSourceFailed(ExceptionDispatchInfo.Capture(e));
                        return;
                    }

                    if (count == 0)
                        break;

                    //This errors out when the process gets closed prematurely (timeout/cancellation) due to stdin getting closed/disposed of
                    target.Write(buffer, 0, count);
                }

                delivery.MarkFinished();
            }
            // The process let go of the read end before it had everything. Nobody is waiting on this task,
            // so the failure is recorded by the delivery going unmarked rather than by an exception no one would see.
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                //it looks like either the stream has to be closed, or an "end of file" char (-1 in int language) must be written to the stream
                Release(target);
                inputData.Dispose();
            }
        }

        /// <summary>
        /// Drains the process' error output for as long as there is any, keeping the tail of it.
        /// Draining has to continue past the cap: a full pipe stops the process writing, and it writes to stdout through the same stalls.
        /// </summary>
        private static void ReadErrorOutput(Stream errorStream, ErrorOutputBuffer buffer, CancellationToken cancellation)
        {
            var chunk = new byte[4096];

            /* Whatever has been collected stays usable even if the reading ends badly, so every way out of here is quiet.
             * On Unix, closing a pipe under a blocked read surfaces as an IOException rather than an end of stream. */
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    int count = errorStream.Read(chunk, 0, chunk.Length);
                    if (count == 0)
                        return;

                    buffer.Write(chunk, count);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static void ProcessExitCode(IExternalProcess process, int exitTimeoutMs, Task stdErrorTask = null, ErrorOutputBuffer errorOutput = null, Task inputTask = null, InputDelivery inputDelivery = null)
        {
            //sometimes it takes the process a while to quit after closing the std-out
            bool exited = process.WaitForExit(exitTimeoutMs);
            if (!exited)
                process.Kill(true);

            /* When the cmd-line app gets Ctrl+C'd, the process gets it too - directly from the OS, because it shares the console (Windows) / process group (Unix).
             * This may come before the caller's cancellation, or even without one (if the caller doesn't cancel on Ctrl+C) */
            if (exited && process.ExitCode == ExitCode_CtrlC)
                throw new OperationCanceledException("Process has been cancelled");

            if (inputDelivery != null)
            {
                SettleDelivery(inputTask, exitTimeoutMs);

                /* When the input fails, the process' stdin gets closed, which to the process looks like a normal end of input.
                 * So whatever it does after that (exits with any code or doesn't exit at all) is not the actual problem - hence this goes before those checks */
                if (inputDelivery.SourceFailure is ExceptionDispatchInfo sourceFailure)
                {
                    if (sourceFailure.SourceException is IOException readFailure)
                        throw new InputSourceException(readFailure);

                    // Not a read failure (e.g. a bug in a progress handler), so it's rethrown as is - with the original stack trace
                    sourceFailure.Throw();
                }
            }

            if (!exited)
            {
                /* All of the output has been served by this point, but nothing has vouched for it.
                 * The exit code of a killed process is the one the OS terminated it with, never the one the program
                 * would have chosen, so there is nothing here to tell a finished job from an abandoned one. */
                throw new ProcessNotRespondingException(
                    HarvestErrorOutput(stdErrorTask, errorOutput, exitTimeoutMs),
                    isProcessOutputCaptured: errorOutput != null);
            }

            if (process.ExitCode != 0)
            {
                if (errorOutput == null)
                    throw new ExecutionWithExitCodeException(process.ExitCode);

                throw new ExecutionWithExitCodeException(
                    process.ExitCode,
                    HarvestErrorOutput(stdErrorTask, errorOutput, exitTimeoutMs),
                    isProcessOutputCaptured: true);
            }

            /* Last of all: an exit code the process chose for itself outranks this, and every other way a run can end
             * kills the process, which breaks the feeding as a matter of course rather than as a fault of its own. */
            if (inputDelivery != null && !inputDelivery.Finished)
            {
                throw new PrematureExitException(
                    process.ExitCode,
                    HarvestErrorOutput(stdErrorTask, errorOutput, exitTimeoutMs),
                    isProcessOutputCaptured: errorOutput != null);
            }
        }

        /// <summary>
        /// The process closing its input is what lets it exit, so by now the feeding has all but certainly finished
        /// one way or the other; the wait is only to settle the last of the race.
        /// </summary>
        private static void SettleDelivery(Task inputTask, int exitTimeoutMs)
        {
            try
            {
                inputTask?.Wait(exitTimeoutMs);
            }
            catch
            {
                // The outcome is recorded on the delivery itself, so the exception doesn't matter here
            }
        }

        /// <summary>
        /// Gives the reader a moment to catch up and then takes whatever it has, finished or not.
        /// The reader fills a buffer owned out here rather than handing one back at the end, so the text is
        /// there either way and the wait only decides how much of it made it in. That is why the wait is
        /// capped and how it went is of no interest.
        /// Waiting on it for real would be waiting on a stream that may never come to an end - a cancellation token
        /// can't interrupt a read already in progress, so there would be nothing to break the wait.
        /// </summary>
        private static string HarvestErrorOutput(Task stdErrorTask, ErrorOutputBuffer errorOutput, int exitTimeoutMs)
        {
            if (errorOutput == null)
                return null;

            try
            {
                stdErrorTask?.Wait(exitTimeoutMs);
            }
            catch
            {
                // The reader gave up on something unforeseen. Whatever it collected before that still stands,
                // and is worth more here than the failure of the reading replacing the failure being reported.
            }

            return errorOutput.GetText();
        }

        /// <summary>
        /// The outcome of feeding the input to the process. Written by the task doing the feeding and read by the one
        /// reporting on the outcome, so it is deliberately the smallest thing that can carry the answer.
        /// </summary>
        private class InputDelivery
        {
            volatile bool finished;
            volatile ExceptionDispatchInfo sourceFailure;

            /// <summary>
            /// Whether the whole of the caller's input made it to the process.
            /// </summary>
            public bool Finished => finished;

            /// <summary>
            /// Exception thrown when reading the input (with its stack trace); null if there was none.
            /// </summary>
            public ExceptionDispatchInfo SourceFailure => sourceFailure;

            public void MarkFinished()
            {
                finished = true;
            }

            public void MarkSourceFailed(ExceptionDispatchInfo failure)
            {
                sourceFailure = failure;
            }
        }
    }
}