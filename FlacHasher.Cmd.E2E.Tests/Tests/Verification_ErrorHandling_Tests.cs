using FluentAssertions;
using NUnit.Framework;

namespace Andy.FlacHash.Application.Cmd.E2E
{
    // The two tests here are a pair: verification carries on past a file that fails to decode, but abandons the whole run when the decoder can't be started at all
    [TestFixture]
    public class Verification_ErrorHandling_Tests
    {
        static readonly (string FileName, string ExpectedMd5)[] goodFiles =
        {
            (SampleAsset.Sample1.Flac.FileName, SampleAsset.Sample1.ExpectedMd5),
            (SampleAsset.Sample2.Flac.FileName, SampleAsset.Sample2.ExpectedMd5),
            (SampleAsset.Sample3.Flac.FileName, SampleAsset.Sample3.ExpectedMd5)
        };

        DirectoryInfo workingDirectory;

        [OneTimeSetUp]
        public void Setup()
        {
            workingDirectory = TestEnvironment.SetUpWorkingDirWithSettingsFile();
        }

        [OneTimeTearDown]
        public void Teardown()
        {
            workingDirectory?.Delete(recursive: true);
        }

        [Test]
        public async Task Verifying_multiple_files__when_the_decoder_cannot_be_started__fails_the_whole_run__and_produces_no_result_rows_at_all()
        {
            var decoder = WriteUnusableDecoderFile(workingDirectory, "unusable-decoder-verify.exe");
            var filesToVerify = goodFiles.Select(x => GetAsset(x.FileName)).ToArray();
            var hashFile = VerifyCommand.WriteHashFile(workingDirectory, "verify-launch-failure.hash",
                goodFiles.Select(x => (x.FileName, x.ExpectedMd5)));

            var arguments = VerifyCommand.Arguments(hashFile, filesToVerify, decoder, "MD5", HashCommand.FlacStreamDecoderParams);
            var result = await App.Run(workingDirectory, arguments);

            Assert.Multiple(() =>
            {
                result.ExitCode.Should().Be(19, "a decoder that cannot be started at all is fatal for the whole run, not a per-file problem");
                result.StdErr.Should().Contain(decoder.FullName, "the user has to be told which decoder could not be started");
                result.StdOut.Should().BeEmpty(
                    "a decoder that never started means no file was ever attempted - not even the first one - which is what keeping LaunchException out of the Audio.IOException hierarchy guarantees");
                result.StdErr.Should().NotContain("RESULTS",
                    "the results table is only written once every file has been attempted; the run aborts before that point is ever reached");

                foreach (var file in goodFiles)
                    result.StdErr.Should().NotContain(file.FileName,
                        $"{file.FileName} must not appear in a results table that was never produced");
            });
        }

        [Test]
        public async Task Verifying_multiple_files__when_one_of_them_fails_to_decode__reports_it_as_an_error__and_still_verifies_the_rest()
        {
            var filesToVerify = new[]
            {
                GetAsset(goodFiles[0].FileName),
                GetAsset(SampleAsset.TruncatedFlac.FileName),
                GetAsset(goodFiles[1].FileName)
            };
            var hashFile = VerifyCommand.WriteHashFile(workingDirectory, "verify-decode-failure.hash", new[]
            {
                (goodFiles[0].FileName, goodFiles[0].ExpectedMd5),
                (SampleAsset.TruncatedFlac.FileName, "00000000000000000000000000000000"), // never compared - decoding fails before a hash is produced
                (goodFiles[1].FileName, goodFiles[1].ExpectedMd5)
            });

            var arguments = VerifyCommand.Arguments(hashFile, filesToVerify, TestEnvironment.GetFlacDecoder(), "MD5", HashCommand.FlacStreamDecoderParams);
            var result = await App.Run(workingDirectory, arguments);

            Assert.Multiple(() =>
            {
                result.ExitCode.Should().Be(0,
                    "with continueOnError enabled, a per-file decoding failure is collected as a result row rather than thrown, so the overall run still succeeds");
                result.StdOut.Should().Contain($"{SampleAsset.TruncatedFlac.FileName} => Error",
                    "the corrupt file must be reported as a failure");
                result.StdOut.Should().Contain($"{goodFiles[0].FileName} => Match",
                    "verification must carry on to the files after the one that failed to decode");
                result.StdOut.Should().Contain($"{goodFiles[1].FileName} => Match",
                    "verification must carry on to the files after the one that failed to decode");
            });
        }

        static FileInfo GetAsset(string fileName) => TestEnvironment.GetTestAsset(fileName);

        /// <summary>
        /// Plain text, not marked executable: Process.Start fails on both platforms (bad EXE format on Windows, permission denied on Linux).
        /// </summary>
        static FileInfo WriteUnusableDecoderFile(DirectoryInfo directory, string fileName)
        {
            var file = new FileInfo(Path.Combine(directory.FullName, fileName));

            File.WriteAllText(file.FullName, "not an executable");

            return file;
        }
    }
}
