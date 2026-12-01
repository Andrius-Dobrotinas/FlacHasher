using System;
using System.IO;

namespace Andy.ExternalProcess
{
    /// <summary>
    /// Indicates that the input being fed to the process couldn't be read part way through.
    /// When that happens, the process' stdin gets closed, which to the process looks like a normal end of input.
    /// It's not the process' fault, hence not an <see cref="ExecutionException"/>. The <see cref="IOException"/> is the inner exception.
    /// </summary>
    public class InputSourceException : Exception
    {
        public InputSourceException(IOException innerException)
            : base($"Couldn't read the input file: {innerException.Message}", innerException)
        {
        }
    }
}
