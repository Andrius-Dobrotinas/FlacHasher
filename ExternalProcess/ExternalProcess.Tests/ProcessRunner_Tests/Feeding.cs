using NUnit.Framework;
using System;
using System.IO;
using System.Threading;

namespace Andy.ExternalProcess.ProcessRunner_Tests
{
    /// <summary>
    /// Feeding a process through its standard input, and what it means when it stops listening - or when the input itself fails.
    /// A pipe holds only so much, so a process that gives up on its input part way leaves the writing
    /// blocked on a full pipe and then broken - the same thing `head` does to whatever feeds it.
    /// </summary>
    [Timeout(60000)]
    public class Feeding
    {
        const string errorText = "THAT-WILL-DO";


        [Test]
        public void When_TheProcess_StopsReading_BeforeItHasEverything__And_Exits_Successfully__Must_Throw_PrematureExitException()
        {
            var outputStream = Decoder.Run(GivesUpOnItsInput(), new MemoryStream(TestPayload.LargeBytes));

            var exception = Assert.Throws<PrematureExitException>(() => Util.Read(outputStream));

            Assert.AreEqual(0, exception.ExitCode, "The process really did exit, and chose this code itself");
        }

        /// <summary>
        /// A code the process chose for itself says more than the fact that it stopped listening.
        /// </summary>
        [Test]
        public void When_TheProcess_StopsReading_BeforeItHasEverything__But_Exits_WithAnErrorCode__Must_Report_TheErrorCode_Instead()
        {
            var outputStream = Decoder.Run(
                GivesUpOnItsInput().ExitCode(4).ErrorMessage(errorText),
                new MemoryStream(TestPayload.LargeBytes));

            var exception = Assert.Throws<ExecutionWithExitCodeException>(() => Util.Read(outputStream));

            Assert.IsNotInstanceOf<PrematureExitException>(exception);
            Assert.AreEqual(4, exception.ExitCode);
            Assert.That(exception.ProcessErrorOutput, Does.Contain(errorText));
        }

        /// <summary>
        /// When the input fails, the process' stdin gets closed, which to the process looks like a normal end of input.
        /// So whatever it does after that (even exiting with an error code) is not the actual problem.
        /// </summary>
        [TestCaseSource(nameof(GetProcessesAfterInputFails))]
        public void When_TheInput_CannotBeRead_PartWayThrough__Must_Throw_InputSourceException_CarryingWhatTheInputThrew__RegardlessOfWhatTheProcess_DoesAfter(DecoderArgs processAfterInputFails)
        {
            var failure = new IOException("The specified network name is no longer available");

            var outputStream = Decoder.Run(processAfterInputFails, InputFailingPartWayThrough(failure));

            var exception = Assert.Throws<InputSourceException>(() => Util.Read(outputStream));

            Assert.AreSame(failure, exception.InnerException, "Must carry the actual read error");
        }

        static IEnumerable<TestCaseData> GetProcessesAfterInputFails()
        {
            yield return ProcessCase("Exits successfully", DecoderArgs.ReadingStdin());
            yield return ProcessCase("Exits with an error code", DecoderArgs.ReadingStdin().ExitCode(4).ErrorMessage(errorText));
            yield return ProcessCase("Never exits", DecoderArgs.ReadingStdin().Linger(DecoderArgs.WaitForever));
        }

        static TestCaseData ProcessCase(string name, DecoderArgs processAfterInputFails)
        {
            return new TestCaseData(processAfterInputFails).SetName($"{{m}}({name})");
        }

        /// <summary>
        /// A non-IO exception from the input's Read is not a read failure (e.g. it comes from a progress handler), so it must not be reported as one.
        /// </summary>
        [Test]
        public void When_SomethingOtherThanReading_Fails_DuringTheInputsRead__Must_Throw_ThatException_AsItIs()
        {
            var failure = new InvalidOperationException("Emulated failure of a progress handler");

            var outputStream = Decoder.Run(DecoderArgs.ReadingStdin(), InputFailingPartWayThrough(failure));

            var exception = Assert.Throws<InvalidOperationException>(() => Util.Read(outputStream));

            Assert.AreSame(failure, exception, "Must be rethrown as is");
        }

        /// <summary>
        /// Ctrl+C goes before the input failure, same as before everything else.
        /// </summary>
        [Test]
        public void When_TheInput_CannotBeRead_PartWayThrough__But_TheProcess_Reports_ItWasCtrlCd__Must_Throw_OperationCanceledException()
        {
            var outputStream = Decoder.Run(
                DecoderArgs.ReadingStdin().ExitCode(Decoder.CtrlCExitCode),
                InputFailingPartWayThrough(new IOException("Emulated read failure")));

            Assert.Throws<OperationCanceledException>(() => Util.Read(outputStream));
        }

        [Test]
        public void When_TheProcess_Reads_TheWholeInput__Must_Not_Throw()
        {
            var outputStream = Decoder.Run(
                DecoderArgs.ReadingStdin().ReadChunkSize(64),
                new MemoryStream(TestPayload.LargeBytes));

            var result = Util.Read(outputStream);

            Assert.AreEqual(TestPayload.LargeBytes, result);
        }

        /// <summary>
        /// A decoder's output outgrows its input, so the process is writing far more than it is reading while
        /// the feeding is still going on. Both pipes are in play at once and neither may be allowed to wedge the other.
        /// </summary>
        [Test]
        public void When_TheProcess_Produces_FarMore_ThanItConsumes__Must_Feed_And_Serve_Without_Deadlocking()
        {
            const int expand = 4;

            var outputStream = Decoder.Run(
                DecoderArgs.ReadingStdin().ReadChunkSize(1024).Expand(expand),
                new MemoryStream(TestPayload.LargeBytes));

            var result = Util.Read(outputStream);

            Assert.AreEqual(TestPayload.Expected(TestPayload.LargeBytes, expand), result);
        }

        /// <summary>
        /// The runner takes ownership of the stream it is handed: the caller has no way of knowing when the
        /// feeding is done, so it can't be the one to close it.
        /// </summary>
        [Test]
        public void Must_DisposeOf_TheInputStream_ItWasGiven()
        {
            using (var inputClosed = new ManualResetEventSlim(false))
            {
                var input = new DisposeSignallingMemoryStream(TestPayload.Bytes, inputClosed);

                var outputStream = Decoder.Run(DecoderArgs.ReadingStdin(), input);
                Util.Read(outputStream);

                Assert.IsTrue(inputClosed.Wait(2000));
            }
        }

        /// <summary>
        /// Takes one chunk and finishes, leaving the rest of a payload far bigger than the pipe unread.
        /// No expansion: the point is the input pipe filling up, and a bigger output would stall this on the other one first.
        /// </summary>
        static DecoderArgs GivesUpOnItsInput()
        {
            return DecoderArgs.ReadingStdin().ReadChunkSize(64).FinishAfterReads(1);
        }

        /// <summary>
        /// Returns one chunk and then throws (like a file on a network share when the connection drops).
        /// </summary>
        static ThrowingReadStream InputFailingPartWayThrough(Exception failure)
        {
            return new ThrowingReadStream(TestPayload.LargeBytes, readsBeforeThrowing: 1, maxReadSize: 1024, failure: failure);
        }
    }
}
