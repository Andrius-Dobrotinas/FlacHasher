using NUnit.Framework;
using System;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading;

namespace Andy.ExternalProcess.Unit
{
    /// <summary>
    /// The handful of behaviours a real process cannot be made to produce, and which therefore have to be
    /// staged with a fake one. Everything else about the runner is driven by a real process, on purpose:
    /// a fake can be made to do things no operating system would ever do, and tests written against one
    /// end up asserting the fake's habits rather than the runner's.
    /// </summary>
    [NonParallelizable]
    public class WithAFakeProcess
    {
        const string outputText = "Alright, partner, you know what time it is. Let's keep on rolling!";
        const string errorText = "Here's some error for ya!";

        // Only there so that a run that goes wrong fails the test, instead of hanging it
        const int HangGuardMs = 5000;

        /// <summary>
        /// Kill only asks a process to terminate; it is still alive when the call returns, and its exit code
        /// is unavailable until it actually dies. No real program can be held in that state on demand -
        /// SIGKILL cannot be refused and TerminateProcess cannot be declined.
        /// </summary>
        [Test]
        public void When_TheProcess_StaysAlive_AfterBeingKilled__Must_Not_Ask_ForItsExitCode()
        {
            var target = TestRunner.WithTimeoutInSeconds(-1);

            var process = new ExternalProcessFake(
                stdout: new MemoryStream(Encoding.UTF8.GetBytes(outputText)),
                stdin: null,
                respondToExitRequest: false,
                exitOnKillRequest: false);

            var outputStream = target.GetOutputStream_WaitProcessExitInParallel(process);

            // Asking a process that hasn't died yet for its exit code throws, so reporting anything else would mean having asked
            Assert.Throws<ProcessNotRespondingException>(() => Util.Read(outputStream));

            Assert.True(process.IsKillRequested, "The process has to be killed");
            Assert.False(process.HasExited, "The test has to keep the process alive for it to be meaningful");
            Assert.True(process.IsDisposedOf);
        }

        /// <summary>
        /// A failure of the reading rather than of the process, so it takes a stream that misbehaves rather than a program that does.
        /// </summary>
        [Test]
        public void When_ReadingStdErr_Throws__Must_Still_Report_TheProcess_Failure()
        {
            var target = TestRunner.WithTimeoutInSeconds(-1);

            var process = new ExternalProcessFake(
                stdout: new MemoryStream(Encoding.UTF8.GetBytes(outputText)),
                stdin: null,
                stderr: new ThrowingReadStream(Encoding.UTF8.GetBytes(errorText)),
                exitCode: -1);

            var outputStream = target.GetOutputStream_WaitProcessExitInParallel(process, readStderr: true);

            var exception = Assert.Throws<ExecutionWithExitCodeException>(() => Util.Read(outputStream));

            // Stderr was redirected and would have been reported; that the reading of it came to nothing doesn't change what the flag says
            Assert.True(exception.IsProcessOutputCaptured);
        }

        /// <summary>
        /// On Unix, releasing the error stream while a read is in progress makes that read fail rather than end,
        /// which leaves the reading half-done. What the process said before that is the only explanation of the
        /// failure anyone gets, so it has to reach them.
        /// </summary>
        [Test]
        public void When_ReadingStdErr_Throws_PartWayThrough__TheException_Must_Carry_WhatWasRead_UpToThatPoint()
        {
            const int deliveredBytes = 8;
            var target = TestRunner.WithTimeoutInSeconds(-1, exitTimeoutMs: 2000);

            var process = new ExternalProcessFake(
                stdout: new MemoryStream(Encoding.UTF8.GetBytes(outputText)),
                stdin: null,
                stderr: new ThrowingReadStream(Encoding.UTF8.GetBytes(errorText), readsBeforeThrowing: 1, maxReadSize: deliveredBytes),
                exitCode: -1);

            var outputStream = target.GetOutputStream_WaitProcessExitInParallel(process, readStderr: true);

            var exception = Assert.Throws<ExecutionWithExitCodeException>(() => Util.Read(outputStream));

            Assert.True(exception.IsProcessOutputCaptured);
            Assert.AreEqual(errorText.Substring(0, deliveredBytes), exception.ProcessErrorOutput);
        }

        /// <summary>
        /// A stream that never answers a read. A real process' error stream comes to an end when it exits,
        /// so nothing a real one does leaves the reading outstanding at the point of reporting.
        /// </summary>
        [TestCase(100)]
        [TestCase(300)]
        public void When_ReadingStdErr_NeverFinishes__Must_Still_Report_TheProcess_Failure(int exitTimeoutMs)
        {
            var target = TestRunner.WithTimeoutInSeconds(-1, exitTimeoutMs: exitTimeoutMs);

            using (var stderrReadSignal = new AutoResetEvent(false))
            {
                var stderr = new SignalWaitingMemoryStream(Encoding.UTF8.GetBytes(errorText), stderrReadSignal, maxReadSize: 8);
                var process = new ExternalProcessFake(
                    stdout: new MemoryStream(Encoding.UTF8.GetBytes(outputText)),
                    stdin: null,
                    stderr: stderr,
                    exitCode: -1);

                var outputStream = target.GetOutputStream_WaitProcessExitInParallel(process, readStderr: true);

                stderrReadSignal.Set();

                Assert.Throws<ExecutionWithExitCodeException>(() => Util.Read(outputStream));
                Assert.True(process.IsDisposedOf, "Still must dispose of the process");
            }
        }

        /// <summary>
        /// A real process that failed to start has no OS handle, so there's nothing to check to see whether it was disposed of.
        /// That's why this uses a fake process, which records the Dispose call.
        /// </summary>
        [Test]
        public void When_TheProcess_CannotBeStarted__Must_DisposeOf_It()
        {
            var target = TestRunner.WithTimeoutInSeconds(-1);

            var process = new UnstartableProcessFake();

            Assert.Throws<LaunchException>(() => target.GetOutputStream_WaitProcessExitInParallel(process));

            Assert.True(process.IsDisposedOf);
        }

        /// <summary>
        /// The runner is responsible for disposing of the input that it was given, however the run ends. That includes a run that
        /// gets torn down before any of its background threads (the ones that work with stdin and stdout) have had a chance to run.
        /// A real process gets that way only by chance (the scheduler's), so this stages it with
        /// <see cref="ProcessOnlyBackgroundThreadsReachLate"/>, which makes it happen every time.
        /// </summary>
        [Test, Timeout(30000)]
        public void When_TheReturnedStream_IsDisposedOf_Immediately__Must_Still_DisposeOf_TheInput()
        {
            var target = TestRunner.WithTimeoutInSeconds(-1);

            using (var inputDisposed = new ManualResetEventSlim(false))
            {
                var inputStream = new DisposeSignallingMemoryStream(Encoding.UTF8.GetBytes(outputText), inputDisposed);
                var process = new ProcessOnlyBackgroundThreadsReachLate(
                    stdout: new MemoryStream(Encoding.UTF8.GetBytes(outputText)),
                    stdin: new MemoryStream());

                var outputStream = target.GetOutputStream_WaitProcessExitInParallel(process, inputStream);
                outputStream.Dispose();

                Assert.True(inputDisposed.Wait(HangGuardMs), "The runner must dispose of the input it was given even if it never got to feed it");
            }
        }

        /// <summary>
        /// Same as <see cref="When_TheReturnedStream_IsDisposedOf_Immediately__Must_Still_DisposeOf_TheInput"/>,
        /// except that here the run tears itself down, because the cancellation came before it started.
        /// </summary>
        [Test, Timeout(30000)]
        public void When_TheRun_IsCancelledBeforeItStarts__Must_Still_DisposeOf_TheInput()
        {
            var target = TestRunner.WithTimeoutInSeconds(-1);

            using (var inputDisposed = new ManualResetEventSlim(false))
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                var inputStream = new DisposeSignallingMemoryStream(Encoding.UTF8.GetBytes(outputText), inputDisposed);
                var process = new ProcessOnlyBackgroundThreadsReachLate(
                    stdout: new MemoryStream(Encoding.UTF8.GetBytes(outputText)),
                    stdin: new MemoryStream());

                var outputStream = target.GetOutputStream_WaitProcessExitInParallel(process, inputStream, cancellation: cancellation.Token);
                outputStream.Dispose();

                Assert.True(inputDisposed.Wait(HangGuardMs), "The runner must dispose of the input it was given even if it never got to feed it");
            }
        }

        /// <summary>
        /// A process whose stdin is reachable at any time from the thread that created it. Any other thread reaches it only after
        /// the process has been disposed of, and then it throws, like a real <see cref="System.Diagnostics.Process"/> does.
        /// It stands for the runner's background threads getting scheduled after the run is over,
        /// whichever way the runner hands them what they need.
        /// </summary>
        class ProcessOnlyBackgroundThreadsReachLate : ExternalProcessFake
        {
            readonly int creatorThreadId = Environment.CurrentManagedThreadId;

            public ProcessOnlyBackgroundThreadsReachLate(Stream stdout, Stream stdin) : base(stdout: stdout, stdin: stdin)
            {
            }

            public override StreamWriter StandardInput
            {
                get
                {
                    if (Environment.CurrentManagedThreadId != creatorThreadId)
                    {
                        SpinWait.SpinUntil(() => IsDisposedOf, HangGuardMs);

                        if (IsDisposedOf)
                            throw new InvalidOperationException("StandardInput has not been redirected");
                    }

                    return base.StandardInput;
                }
                set => base.StandardInput = value;
            }
        }

        /// <summary>
        /// <see cref="Start"/> throws, the same way a real process does when its executable is missing.
        /// </summary>
        class UnstartableProcessFake : ExternalProcessFake
        {
            public override bool Start()
            {
                throw new Win32Exception(2, "The system cannot find the file specified");
            }
        }
    }
}
