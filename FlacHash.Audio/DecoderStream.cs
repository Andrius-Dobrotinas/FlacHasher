using Andy.ExternalProcess;
using System;
using System.Collections.Generic;
using System.IO;

namespace Andy.FlacHash.Audio
{
    /// <summary>
    /// Read-only.
    /// On any error, throws <see cref="GenericDecoderException"/> or a more specific <see cref="DecoderException"/>,
    /// except when there's an error reading the input (<see cref="InputSourceException"/>), which is passed on as it is.
    /// </summary>
    public class DecoderStream : Stream
    {
        private readonly Stream source;

        public DecoderStream(Stream source)
        {
            this.source = source;
        }

        public override bool CanRead => Try(() => source.CanRead);
        public override bool CanSeek => Try(() => source.CanSeek);
        public override bool CanWrite => false;
        public override long Length => Try(() => source.Length);
        public override long Position
        {
            get => Try(() => source.Position);
            set => Try(() => { source.Position = value; return true; });
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Try(() => source.Read(buffer, offset, count));
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            return Try(() => source.Seek(offset, origin));
        }

        protected override void Dispose(bool disposing)
        {
            Try(() => { source.Dispose(); return true; });

            base.Dispose(disposing);
        }

        private static TResult Try<TResult>(Func<TResult> operation)
        {
            try
            {
                return operation();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (LaunchException)
            {
                // A launch failure can't reach here today (the process is started eagerly, before this stream exists), but if that ever changes, it must not be swallowed as a per-file GenericDecoderException
                throw;
            }
            catch (ExecutionException e)
            {
                throw new DecoderException(e);
            }
            // The input couldn't be read, which is not the decoder's failure.
            catch (InputSourceException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new GenericDecoderException(e);
            }
        }

        public override void SetLength(long value)
        {
            throw new NotImplementedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// There is nothing to flush on a read-only stream, and a caller passing one on to something that flushes
        /// what it's given has done nothing wrong.
        /// </summary>
        public override void Flush()
        {
        }
    }
}