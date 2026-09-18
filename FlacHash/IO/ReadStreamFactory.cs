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
            // Anything this call can fail with is a failure to open the file; an argument exception is a bug of mine - hence no exception type conversion
            catch (Exception e) when (e is not ArgumentException)
            {
                throw new InputReadingException(sourceFile.FullName, e);
            }
        }
    }
}