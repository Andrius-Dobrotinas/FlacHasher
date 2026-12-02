using System;
using System.IO;

namespace Andy.FlacHash.Audio
{
    /// <summary>
    /// Indicates a failure to read an input file on this side of the exchange, as opposed to anything the decoder makes of it.
    /// </summary>
    public class InputReadingException : IOException
    {
        public FileInfo File { get; }

        public InputReadingException(FileInfo file, Exception exception)
            : base($"Failed to read the input file: {file.FullName}. {exception.Message}", exception)
        {
            File = file;
        }
    }
}
