using Andy.ExternalProcess;
using Andy.FlacHash.Audio;
using Andy.FlacHash.Crypto;
using System;
using System.IO;
using System.Threading;

namespace Andy.FlacHash.Hashing
{
    public interface IFileHasher
    {
        byte[] ComputeHash(FileInfo sourceFile, CancellationToken cancellation);
    }

    public class FileHasher : IFileHasher
    {
        private readonly IAudioFileDecoder fileDecoder;
        private readonly IHasher hasher;

        public FileHasher(IAudioFileDecoder decoder, IHasher hasher)
        {
            fileDecoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
            this.hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        }

        public byte[] ComputeHash(FileInfo sourceFile, CancellationToken cancellation = default)
        {
            try
            {
                using (Stream contents = fileDecoder.Read(sourceFile, cancellation))
                {
                    return hasher.ComputeHash(contents);
                }
            }
            catch (InputSourceException e)
            {
                throw new InputReadingException(sourceFile, e.InnerException);
            }
        }
    }
}