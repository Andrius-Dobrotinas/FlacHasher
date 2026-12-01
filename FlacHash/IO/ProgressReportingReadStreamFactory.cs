using System;
using System.Collections.Generic;
using System.IO;
using Andy.FlacHash.Audio;
using Andy.IO;

namespace Andy.FlacHash.IO
{
    public class ProgressReportingReadStreamFactory : IFileReadStreamFactory
    {
        private readonly IProgress<int> progressReporter;

        public ProgressReportingReadStreamFactory(IProgress<int> progressReporter)
        {
            this.progressReporter = progressReporter;
        }

        public Stream CreateStream(FileInfo sourceFile)
        {
            if (sourceFile.Exists == false)
                throw new InputFileNotFoundException(sourceFile.FullName);

            ProgressReportingReadOnlyFileStream stream;
            try
            {
                stream = new ProgressReportingReadOnlyFileStream(sourceFile.FullName);
            }
            // This only failes when opening the file; what's left is an ArgumentException (this code passed the wrong arguments - and that's not a runtime problem)
            catch (Exception e) when (e is not ArgumentException)
            {
                throw new InputReadingException(sourceFile, e);
            }

            stream.BytesRead += new BytesReadHandler(progressReporter.Report);

            return stream;
        }
    }
}