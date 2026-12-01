using System;
using System.Collections.Generic;
using System.IO;
using Andy.FlacHash.Audio;

namespace Andy.FlacHash.IO
{
    public class ReadStreamFactory : IFileReadStreamFactory
    {
        public Stream CreateStream(FileInfo sourceFile)
        {
            if (sourceFile.Exists == false)
                throw new InputFileNotFoundException(sourceFile.FullName);

            try
            {
                return new FileStream(sourceFile.FullName, FileMode.Open, FileAccess.Read);
            }
            // This only failes when opening the file; what's left is an ArgumentException (this code passed the wrong arguments - and that's not a runtime problem)
            catch (Exception e) when (e is not ArgumentException)
            {
                throw new InputReadingException(sourceFile, e);
            }
        }
    }
}