namespace Andy.FlacHash.Application.Cmd.E2E
{
    static class VerifyCommand
    {
        /// <summary>
        /// Matches HashFileReader.Default.HashfileEntrySeparator - this project has no assembly reference to FlacHash, only a build-order one
        /// </summary>
        const string defaultHashfileSeparator = ":";

        public static string[] Arguments(FileInfo hashFile, IEnumerable<FileInfo> inputFiles, FileInfo decoder, string algorithm, string[] decoderParams, bool printProgress = false)
        {
            var arguments = new List<string>
            {
                "verify",
                $"--hash={hashFile.FullName}",
                $"--decoder={decoder.FullName}",
                $"--algorithm={algorithm}",
                "--process-timeout=30",
                $"--decoder-verbose={printProgress}"
            };

            arguments.AddRange(inputFiles.Select(x => $"--input={x.FullName}"));
            arguments.AddRange(decoderParams.Select(x => $"--params={x}"));

            return arguments.ToArray();
        }

        /// <summary>
        /// Writes a hashfile (name:hash per line, using the reader's default separator) into <paramref name="directory"/>.
        /// </summary>
        public static FileInfo WriteHashFile(DirectoryInfo directory, string fileName, IEnumerable<(string FileName, string Hash)> entries)
        {
            var file = new FileInfo(Path.Combine(directory.FullName, fileName));

            File.WriteAllLines(file.FullName, entries.Select(x => $"{x.FileName}{defaultHashfileSeparator}{x.Hash}"));

            return file;
        }
    }
}
