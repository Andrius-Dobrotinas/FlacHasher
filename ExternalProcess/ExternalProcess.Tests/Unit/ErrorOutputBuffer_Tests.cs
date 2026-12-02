using NUnit.Framework;
using System;
using System.Linq;
using System.Text;

namespace Andy.ExternalProcess.Unit
{
    /// <summary>
    /// The ring the process' error output is kept in. What comes out of it is asserted byte for byte, in order:
    /// the tests that drive it through a real process only ever look for a marker in the text, and a marker
    /// survives most ways of getting the order wrong.
    /// </summary>
    public class ErrorOutputBuffer_Tests
    {
        const int cap = 16;

        [TestCase(0)]
        [TestCase(-2)]
        [TestCase(int.MinValue)]
        public void When_TheCap_IsNeither_Positive_Nor_Unbounded__Must_Reject_It(int maxBytes)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ErrorOutputBuffer(maxBytes));
        }

        [Test]
        public void When_NothingHasBeenWritten__Must_Be_Empty()
        {
            Assert.IsEmpty(new ErrorOutputBuffer(cap).GetText());
        }

        [TestCase("short")]
        [TestCase("exactly-the-cap!")]
        public void When_TheOutput_Fits__Must_Keep_AllOfIt(string text)
        {
            Assume.That(text.Length, Is.LessThanOrEqualTo(cap));
            var target = new ErrorOutputBuffer(cap);

            Write(target, text);

            Assert.AreEqual(text, target.GetText());
        }

        [Test]
        public void When_TheOutput_Fits__WrittenInPieces__Must_Keep_AllOfIt_InOrder()
        {
            var target = new ErrorOutputBuffer(cap);

            Write(target, "one");
            Write(target, "two");
            Write(target, "three");

            Assert.AreEqual("onetwothree", target.GetText());
        }

        /// <summary>
        /// The whole point of the ring: the error lands at the end of the output, so the end is what has to survive.
        /// </summary>
        [Test]
        public void When_TheOutput_Overruns_TheCap__Must_Keep_TheLastBytes_InOrder()
        {
            var target = new ErrorOutputBuffer(cap);

            Write(target, "0123456789abcdefghij");

            Assert.AreEqual("456789abcdefghij", target.GetText());
        }

        /// <summary>
        /// The overrun happens part way through a write rather than between two of them, so the surviving bytes
        /// start mid-source and the ring is written to on both sides of its end.
        /// </summary>
        [Test]
        public void When_AWrite_Straddles_TheEndOfTheRing__Must_Keep_TheLastBytes_InOrder()
        {
            var target = new ErrorOutputBuffer(cap);

            Write(target, "0123456789");
            Write(target, "abcdefghij");

            Assert.AreEqual("456789abcdefghij", target.GetText());
        }

        /// <summary>
        /// Nothing of the write before it can survive, and only the last cap bytes of the write itself can.
        /// </summary>
        [Test]
        public void When_ASingleWrite_IsLarger_ThanTheWholeRing__Must_Keep_ItsLastBytes_InOrder()
        {
            var target = new ErrorOutputBuffer(cap);

            Write(target, "gone");
            Write(target, "0123456789abcdefghijklmnopqrstuvwxyz");

            Assert.AreEqual("klmnopqrstuvwxyz", target.GetText());
        }

        /// <summary>
        /// Filling the ring exactly leaves the next write starting from its beginning, which is the one position
        /// where "where the oldest byte is" and "where the next one goes" are the same answer.
        /// </summary>
        [Test]
        public void When_AWrite_Ends_ExactlyOn_TheEndOfTheRing__Must_Keep_TheLastBytes_InOrder()
        {
            var target = new ErrorOutputBuffer(cap);

            Write(target, "0123456789abcdef");
            Assert.AreEqual("0123456789abcdef", target.GetText(), "Full, and nothing lost yet");

            Write(target, "ghij");

            Assert.AreEqual("456789abcdefghij", target.GetText());
        }

        [Test]
        public void When_WritingNothing__Must_Leave_WhatIsThere_Alone()
        {
            var target = new ErrorOutputBuffer(cap);

            Write(target, "kept");
            target.Write(Encoding.UTF8.GetBytes("ignored"), 0);

            Assert.AreEqual("kept", target.GetText());
        }

        /// <summary>
        /// The reader hands over a chunk buffer it reuses, so only the first <c>count</c> bytes of it are this run's.
        /// </summary>
        [Test]
        public void Must_Take_Only_TheFirst_CountBytes_OfTheChunk()
        {
            var target = new ErrorOutputBuffer(cap);

            target.Write(Encoding.UTF8.GetBytes("new-stale-stale"), 3);

            Assert.AreEqual("new", target.GetText());
        }

        [Test]
        public void When_Unbounded__Must_Keep_TheWholeOutput_HoweverLarge()
        {
            var target = new ErrorOutputBuffer(ErrorOutputBuffer.Unbounded);
            var expected = string.Concat(Enumerable.Repeat("0123456789", 500));

            foreach (var piece in Enumerable.Repeat("0123456789", 500))
                Write(target, piece);

            Assert.AreEqual(expected, target.GetText());
        }

        static void Write(ErrorOutputBuffer target, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            target.Write(bytes, bytes.Length);
        }
    }
}
