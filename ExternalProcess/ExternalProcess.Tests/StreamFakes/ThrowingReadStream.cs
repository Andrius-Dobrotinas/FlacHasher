using System;
using System.Collections.Generic;
using System.IO;

namespace Andy.ExternalProcess
{
    /// <summary>
    /// Throws on a specified read - to emulate a stream that fails unexpectedly while being read.
    /// <c>readsBeforeThrowing</c> and <c>maxReadSize</c> specify which read to throw on
    /// so that some of the source has come through by the time it happens.
    /// <c>failure</c> - the exception to throw (<see cref="IOException"/> if not specified).
    /// </summary>
    class ThrowingReadStream : MemoryStream
    {
        readonly int readsBeforeThrowing;
        readonly int maxReadSize;
        readonly Exception failure;
        int reads;

        public ThrowingReadStream(byte[] source, int readsBeforeThrowing = 0, int maxReadSize = int.MaxValue, Exception failure = null) : base(source)
        {
            this.readsBeforeThrowing = readsBeforeThrowing;
            this.maxReadSize = maxReadSize;
            this.failure = failure;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (reads++ >= readsBeforeThrowing)
                throw failure ?? new IOException("Emulated read failure");

            return base.Read(buffer, offset, Math.Min(count, maxReadSize));
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotImplementedException();
        }
    }
}
