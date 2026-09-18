using Andy.FlacHash.Audio;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;

namespace Andy.FlacHash.IO
{
    /// <summary>
    /// Works against real files: opening one is the whole of what's under test, and faking that away would leave nothing to assert.
    /// </summary>
    public class ProgressReportingReadStreamFactory_Tests
    {
        private DirectoryInfo directory;
        private RecordingProgress progress;
        private ProgressReportingReadStreamFactory target;

        [SetUp]
        public void Setup()
        {
            directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"flachash-{Guid.NewGuid()}"));
            progress = new RecordingProgress();
            target = new ProgressReportingReadStreamFactory(progress);
        }

        [TearDown]
        public void Teardown()
        {
            directory.Delete(recursive: true);
        }

        [Test]
        public void When_the_file_cannot_be_opened__must_report_a_failure_to_read_the_input()
        {
            var file = CreateFile(new byte[] { 1, 2, 3 });

            using (new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var exception = Assert.Throws<InputReadingException>(() => target.CreateStream(file));

                Assert.That(exception.Filename, Is.EqualTo(file.FullName));
                Assert.That(exception.InnerException, Is.Not.Null, "what the file system said is the only account of why it wouldn't open");
            }
        }

        [Test]
        public void When_the_file_is_not_there__must_report_it_missing__rather_than_a_failure_to_read_it()
        {
            var file = new FileInfo(Path.Combine(directory.FullName, "no-such-file.flac"));

            Assert.Throws<InputFileNotFoundException>(() => target.CreateStream(file));
        }

        [Test]
        public void Must_return_a_stream_over_the_file_contents()
        {
            var contents = new byte[] { 9, 8, 7, 6, 5 };
            var file = CreateFile(contents);

            using (var stream = target.CreateStream(file))
            {
                var read = new byte[contents.Length];
                stream.Read(read, 0, read.Length);

                Assert.That(read, Is.EqualTo(contents));
            }
        }

        [Test]
        public void Must_return_a_stream_that_reports_the_size_of_each_read()
        {
            var file = CreateFile(new byte[] { 9, 8, 7, 6, 5 });

            using (var stream = target.CreateStream(file))
            {
                stream.Read(new byte[2], 0, 2);
                stream.Read(new byte[3], 0, 3);

                Assert.That(progress.Reports, Is.EqualTo(new[] { 2, 3 }));
            }
        }

        private FileInfo CreateFile(byte[] contents)
        {
            var path = Path.Combine(directory.FullName, $"{Guid.NewGuid()}.flac");
            File.WriteAllBytes(path, contents);

            return new FileInfo(path);
        }

        /// <summary>
        /// <see cref="Progress{T}"/> hands the callback to a synchronization context, which makes the reporting arrive too late to assert on.
        /// </summary>
        private class RecordingProgress : IProgress<int>
        {
            public IList<int> Reports { get; } = new List<int>();

            public void Report(int value)
            {
                Reports.Add(value);
            }
        }
    }
}
