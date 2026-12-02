using Andy.ExternalProcess;
using Andy.FlacHash.Audio;
using Moq;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Andy.FlacHash.Hashing
{
    public class MultipleFileHasherTests
    {
        private MultiFileHasher target;
        private Mock<IFileHasher> hasher;

        [SetUp]
        public void Setup()
        {
            hasher = new Mock<IFileHasher>();
            target = new MultiFileHasher(hasher.Object, true);
        }

        MultiFileHasher CreateTarget(bool failOnError)
        {
            return new MultiFileHasher(hasher.Object, failOnError);
        }

        [TestCaseSource(nameof(GetFiles))]
        public void Must_Not_ComputeHashes_UntilResultsAreEnumerated(IList<FileInfo> files)
        {
            target.ComputeHashes(files);

            hasher.Verify(
                x => x.ComputeHash(
                    It.IsAny<FileInfo>(),
                    It.IsAny<CancellationToken>()),
                Times.Never,
                "Must not do anything before enumeration");
        }

        [TestCaseSource(nameof(GetFiles))]
        public void Must_ComputeHashes_ForEachFile_WhenResultsAreEnumerated(IList<FileInfo> files)
        {
            var cancellation = new CancellationTokenSource().Token;

            target.ComputeHashes(files, cancellation)
                .ToArray();

            hasher.Verify(
                x => x.ComputeHash(
                    It.IsAny<FileInfo>(),
                    It.Is<CancellationToken>(arg => arg == cancellation)),
                Times.Exactly(files.Count),
                "Must invoke the hash computation function for each file");

            for (int i = 0; i < files.Count; i++)
            {
                hasher.Verify(
                x => x.ComputeHash(
                    It.Is<FileInfo>(
                        arg => arg == files[i]),
                    It.IsAny<CancellationToken>()),
                $"Must invoke the hash computation function for file. Expected for file at position {i} ('{files[i].FullName}')");
            }
        }

        [TestCaseSource(nameof(GetFilesWithResults))]
        public void Must_Return_HashComputation_Result_AlongWith_File(IList<KeyValuePair<FileInfo, byte[]>> filesWithResults)
        {
            var files = filesWithResults.Select(x => x.Key).ToArray();
            var expectedResults = filesWithResults.Select(x => x.Value);

            foreach (var (file, hash) in filesWithResults)
                hasher.Setup(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == file),
                        It.IsAny<CancellationToken>()))
                    .Returns(hash);

            var results = target.ComputeHashes(files)
                .ToArray();

            AssertThat.CollectionsMatchExactly(results.Select(x => x.File), files, "Files");
            AssertThat.CollectionsMatchExactly(results.Select(x => x.Hash), expectedResults, "Hashes");
        }

        [TestCaseSource(nameof(GetFilesWithExceptions))]
        public void When_Hasher_ThrowsCancellationException_Must_Rethrow(IList<(FileInfo, byte[], Exception)> filesWithResults)
        {
            var files = filesWithResults.Select(x => x.Item1).ToArray();

            foreach (var (file, hash, exception) in filesWithResults)
                hasher.Setup(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == file),
                        It.IsAny<CancellationToken>()))
                    .Returns<FileInfo, CancellationToken>((f, c) => hash ?? throw new OperationCanceledException("!!"));

            Assert.Throws<OperationCanceledException>(
                () => target.ComputeHashes(files, new CancellationTokenSource().Token)
                            .ToArray());
        }
        
        [TestCaseSource(nameof(GetFilesWithAudIOExceptions))]
        public void When_ComputationErrorsOut_With_AudioIOException_And_ConfiguredToContinueOnError__Must_ProcessAllFiles_And_ReturnException_For_FailedOnes(IList<(FileInfo, byte[], Exception)> filesWithResults)
        {
            var expected = filesWithResults.Select(x => new FileHashResult { File = x.Item1, Hash = x.Item2, Exception = x.Item3 }).ToArray();
            var files = expected.Select(x => x.File).ToArray();

            foreach (var item in expected)
                hasher.Setup(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == item.File),
                        It.IsAny<CancellationToken>()))
                    .Returns<FileInfo, CancellationToken>((f, c) => item.Hash ?? throw item.Exception);

            target = CreateTarget(true);

            var results = target.ComputeHashes(files)
                .ToArray();

            AssertThat.CollectionsMatchExactly(results.Select(x => x.File), files, "Files");
            AssertThat.CollectionsMatchExactly(results.Select(x => x.Hash), expected.Select(x => x.Hash), "Hashes");
            AssertThat.CollectionsMatchExactly(results.Select(x => x.Exception), expected.Select(x => x.Exception), toString: x => x?.Message, "Exceptions");
        }

        [Test]
        public void When_ComputationErrorsOut_With_LaunchException__EvenWhen_ConfiguredToContinueOnError__Must_Rethrow_And_Leave_TheRemainingFiles_Untouched()
        {
            var files = new[] { new FileInfo("path1"), new FileInfo("path2"), new FileInfo("path3") };

            hasher.Setup(
                x => x.ComputeHash(
                    It.IsAny<FileInfo>(),
                    It.IsAny<CancellationToken>()))
                .Throws(new LaunchException(new Exception("the decoder wouldn't start")));

            target = CreateTarget(true);

            Assert.Throws<LaunchException>(
                () => target.ComputeHashes(files)
                            .ToArray(),
                "A decoder that can't be started is fatal for the whole run - continuing on error applies to files that failed to decode, not to a decoder that never ran");

            hasher.Verify(
                x => x.ComputeHash(
                    It.IsAny<FileInfo>(),
                    It.IsAny<CancellationToken>()),
                Times.Once,
                "A decoder that won't start won't start for any of the other files either: the run must stop at the first one rather than attempt every single one");
        }

        [TestCaseSource(nameof(GetFilesWithAudIOExceptions))]
        public void When_ComputationErrorsOut_With_AudIOException__And_ConfiguredToFailOnError__Must_Rethrow_TheException_Rightaway_And_Leave_TheRemainingFiles_Untouched(IList<(FileInfo, byte[], Exception)> filesWithResults)
        {
            var files = filesWithResults.Select(x => x.Item1).ToArray();
            var failedFileIndex = filesWithResults.Select((x, i) => (Exception: x.Item3, Index: i)).First(x => x.Exception != null).Index;
            var expectedException = filesWithResults[failedFileIndex].Item3;

            foreach (var (file, hash, exception) in filesWithResults)
                hasher.Setup(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == file),
                        It.IsAny<CancellationToken>()))
                    .Returns<FileInfo, CancellationToken>((f, c) => hash ?? throw exception);

            target = CreateTarget(false);

            Assert.Throws(
                expectedException.GetType(),
                () => target.ComputeHashes(files)
                            .ToArray());

            for (int i = failedFileIndex + 1; i < files.Length; i++)
                hasher.Verify(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == files[i]),
                        It.IsAny<CancellationToken>()),
                    Times.Never,
                    $"Must stop at the first error and not process the files after it. File at position {i} ('{files[i].FullName}') should not have been touched");
        }

        [TestCaseSource(nameof(GetFilesWithExceptions))]
        public void When_ComputationErrorsOut_With_NonAudioException__And_ConfiguredToFailOnError__Must_Rethrow_TheException_Rightaway_And_Leave_TheRemainingFiles_Untouched(IList<(FileInfo, byte[], Exception)> filesWithResults)
        {
            var files = filesWithResults.Select(x => x.Item1).ToArray();
            var failedFileIndex = filesWithResults.Select((x, i) => (Exception: x.Item3, Index: i)).First(x => x.Exception != null).Index;
            var expectedException = filesWithResults[failedFileIndex].Item3;

            foreach (var (file, hash, exception) in filesWithResults)
                hasher.Setup(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == file),
                        It.IsAny<CancellationToken>()))
                    .Returns<FileInfo, CancellationToken>((f, c) => hash ?? throw exception);

            target = CreateTarget(false);

            Assert.Throws(
                expectedException.GetType(),
                () => target.ComputeHashes(files)
                            .ToArray());

            for (int i = failedFileIndex + 1; i < files.Length; i++)
                hasher.Verify(
                    x => x.ComputeHash(
                        It.Is<FileInfo>(arg => arg == files[i]),
                        It.IsAny<CancellationToken>()),
                    Times.Never,
                    $"Must stop at the first error and not process the files after it. File at position {i} ('{files[i].FullName}') should not have been touched");
        }

        private static IEnumerable<TestCaseData> GetFiles()
        {
            yield return new TestCaseData(
                new List<FileInfo>
                {
                    new FileInfo("path")
                });

            yield return new TestCaseData(
                new List<FileInfo>
                {
                    new FileInfo("path1"),
                    new FileInfo("path2"),
                    new FileInfo("path3")
                });
        }

        private static IEnumerable<TestCaseData> GetFilesWithResults()
        {
            yield return new TestCaseData(
                new KeyValuePair<FileInfo, byte[]>[]
                {
                    new KeyValuePair<FileInfo, byte[]>(new FileInfo("path1"), new byte[] { 1, 2, 1, 0 } ),
                    new KeyValuePair<FileInfo, byte[]>(new FileInfo("path2"), new byte[] { 2, 1, 2, 0 } ),
                    new KeyValuePair<FileInfo, byte[]>(new FileInfo("path3"), new byte[] { 3, 2, 3, 1 } )
                });
        }

        private static IEnumerable<TestCaseData> GetFilesWithExceptions()
        {
            yield return new TestCaseData(
                new (FileInfo, byte[], Exception)[]
                {
                    (new FileInfo("path1"), new byte[] { 1, 2, 1, 0 }, null),
                    (new FileInfo("path2"), null, new Exception("error'd out")),
                    (new FileInfo("path3"), new byte[] { 3, 2, 3, 1 }, null )
                });

            yield return new TestCaseData(
                new (FileInfo, byte[], Exception)[]
                {
                    (new FileInfo("path1"), null, new ArithmeticException("outta luck!")),
                    (new FileInfo("path2"), null, new Exception("error'd out - next!")),
                    (new FileInfo("path3"), new byte[] { 3, 2, 3, 1 }, null )
                });
        }

        private static IEnumerable<TestCaseData> GetFilesWithAudIOExceptions()
        {
            yield return new TestCaseData(
                new (FileInfo, byte[], Exception)[]
                {
                    (new FileInfo("path1"), new byte[] { 1, 2, 1, 0 }, null),
                    (new FileInfo("path2"), null, new GenericDecoderException(new Exception("error'd out"))),
                    (new FileInfo("path3"), new byte[] { 3, 2, 3, 1 }, null )
                });

            yield return new TestCaseData(
                new (FileInfo, byte[], Exception)[]
                {
                    (new FileInfo("path1"), null, new InputFileNotFoundException("outta luck!")),
                    (new FileInfo("path2"), null, new InputFileNotFoundException("error'd out - next!")),
                    (new FileInfo("path3"), new byte[] { 3, 2, 3, 1 }, null )
                });
        }
    }
}