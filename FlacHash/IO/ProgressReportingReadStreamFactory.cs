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
            // Anything this call can fail with is a failure to open the file; an argument exception is a bug of mine - hence no exception type conversion
            catch (Exception e) when (e is not ArgumentException)
            {
                throw new InputReadingException(sourceFile.FullName, e);
            }

            stream.BytesRead += new BytesReadHandler(progressReporter.Report);

            return stream;
        }
    }
}