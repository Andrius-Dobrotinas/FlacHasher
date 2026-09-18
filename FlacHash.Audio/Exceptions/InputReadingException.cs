using System;

namespace Andy.FlacHash.Audio
{
    /// <summary>
    /// Indicates a failure to read an input file on this side of the exchange, as opposed to anything the decoder makes of it.
    /// </summary>
    public class InputReadingException : IOException
    {
        public string Filename { get; }

        public InputReadingException(string filename, Exception exception)
            : base($"Failed to read the input file: {filename}. {exception.Message}", exception)
        {
            Filename = filename;
        }
    }
}
