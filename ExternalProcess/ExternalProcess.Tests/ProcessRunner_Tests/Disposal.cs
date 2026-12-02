using NUnit.Framework;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Andy.ExternalProcess.ProcessRunner_Tests
{
    /// <summary>
    /// Letting go of the stream, whether the run is over or not. Disposing of it part way is how a caller
    /// says it wants no more, and it has to be as quiet as closing a file - the caller is the one who asked.
    /// </summary>
    [Timeout(60000)]
    public class Disposal
    {
        /// <summary>
        /// Trickles its output out slowly enough that the run is certain to still be going when the stream is let go of.
        /// </summary>
        static DecoderArgs SlowOutput()
        {
            return DecoderArgs.Reading(TestPayload.LargeSourceFile)
                .ReadChunkSize(64)
                .WriteDelay(20);
        }

        /// <summary>
        /// Never writes a thing, so a read on it has nowhere to go but wait - which makes it certain to be in flight when the stream is let go of.
        /// </summary>
        static DecoderArgs NeverWrites()
        {
            return DecoderArgs.Reading(TestPayload.SourceFile)
                .WriteDelay(DecoderArgs.WaitForever);
        }

        [Test]
        public void When_TheStream_IsDisposedOf_WhileTheProcess_IsStillWriting__Must_Be_Quiet()
        {
            var outputStream = Decoder.Run(SlowOutput());

            outputStream.ReadByte();

            Assert.DoesNotThrow(() => outputStream.Dispose());
        }

        [Test]
        public void When_TheStream_IsDisposedOf_WhileTheProcess_IsStillWriting__A_ReadInFlight_Must_Report_Cancellation()
        {
            var outputStream = Decoder.Run(NeverWrites());

            using (var readStarting = new ManualResetEventSlim())
            {
                var read = Task.Run(() => Util.ReadDirectly(outputStream, beforeFirstRead: readStarting.Set));

                Assert.IsTrue(readStarting.Wait(10000));

                outputStream.Dispose();

                var exception = Assert.Throws<AggregateException>(() => read.Wait(10000));
                Assert.IsInstanceOf<OperationCanceledException>(exception.InnerException);
            }
        }

        [Test]
        public void When_TheStream_IsDisposedOf_WhileTheProcess_IsStillWriting__And_Reading_FromIt_Afterwards_Must_Throw_ObjectDisposedException()
        {
            var outputStream = Decoder.Run(SlowOutput());

            outputStream.ReadByte();
            outputStream.Dispose();

            Assert.Throws<ObjectDisposedException>(() => Util.ReadDirectly(outputStream));
        }

        /// <summary>
        /// A stream read to its end answers every further read with 0, so having been disposed of has to take precedence over that.
        /// </summary>
        [Test]
        public void When_TheStream_IsDisposedOf_OnceReadToTheEnd__And_Reading_FromIt_Afterwards_Must_Throw_ObjectDisposedException()
        {
            var outputStream = Decoder.Run(DecoderArgs.Reading(TestPayload.SourceFile));

            Util.Read(outputStream);
            outputStream.Dispose();

            Assert.Throws<ObjectDisposedException>(() => Util.ReadDirectly(outputStream));
        }

        /// <summary>
        /// Whoever asks before reading - <see cref="Stream.CopyTo(Stream)"/> for one - has to be told what reading would tell them.
        /// The pipe underneath can't be left to answer that: on Linux it still says it can be read after it's been disposed of.
        /// </summary>
        [Test]
        public void When_TheStream_IsDisposedOf__CanRead_Must_Be_False()
        {
            var outputStream = Decoder.Run(DecoderArgs.Reading(TestPayload.SourceFile));

            outputStream.Dispose();

            Assert.IsFalse(outputStream.CanRead);
        }

        [Test]
        public void When_TheStream_IsDisposedOf_AfterTheRun_IsOver__Must_Be_Quiet()
        {
            var outputStream = Decoder.Run(DecoderArgs.Reading(TestPayload.SourceFile));

            Util.Read(outputStream);

            Assert.DoesNotThrow(() => outputStream.Dispose());
        }

        [Test]
        public void When_TheStream_IsDisposedOf_AfterTheRun_IsOver__Must_Be_Quiet__WhenFedThroughStdIn()
        {
            var outputStream = Decoder.Run(DecoderArgs.ReadingStdin(), new MemoryStream(TestPayload.Bytes));

            Util.Read(outputStream);

            Assert.DoesNotThrow(() => outputStream.Dispose());
        }

        /// <summary>
        /// A timeout is reported to whoever goes on reading. A caller that has stopped reading has asked for no more,
        /// so letting go of the stream doesn't hand it the timeout either.
        /// </summary>
        [Test]
        public void When_TheStream_IsDisposedOf_AfterTheRun_HasTimedOut__Must_Be_Quiet()
        {
            using (var inputReleased = new ManualResetEventSlim())
            {
                var outputStream = Decoder.Run(
                    DecoderArgs.ReadingStdin().ReadChunkSize(64).WriteDelay(DecoderArgs.WaitForever),
                    new DisposeSignallingMemoryStream(TestPayload.LargeBytes, inputReleased),
                    timeoutSec: Decoder.ShortTimeoutSec);

                // The process stops reading after one chunk, leaving the feeding blocked on a full pipe until the process dies -
                // and nothing but the timeout kills it here, so the input being let go of means the run has timed out
                inputReleased.Wait();

                Assert.DoesNotThrow(() => outputStream.Dispose());
            }
        }

        [Test]
        public void When_TheStream_IsDisposedOf_Twice__Must_Be_Quiet()
        {
            var outputStream = Decoder.Run(DecoderArgs.Reading(TestPayload.SourceFile));

            Util.Read(outputStream);
            outputStream.Dispose();

            Assert.DoesNotThrow(() => outputStream.Dispose());
        }

        /// <summary>
        /// Disposing of it is the caller saying it wants no more, so the process has no reason to be left running.
        /// </summary>
        [Test]
        public void When_TheStream_IsDisposedOf_WhileTheProcess_IsStillWriting__Must_Not_Leave_ItRunning()
        {
            var outputStream = Decoder.Run(
                DecoderArgs.Reading(TestPayload.SourceFile).KeepStdoutOpen(DecoderArgs.WaitForever));

            // Returning at all means the process is gone: closing waits for it, and this one would never end on its own
            Assert.DoesNotThrow(() => outputStream.Dispose());
        }
    }
}
