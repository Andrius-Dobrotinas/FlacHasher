namespace Andy.ExternalProcess
{
    /// <summary>
    /// Indicates that an external process reported its own exit code, unlike failures where none can be trusted
    /// (e.g. a process getting terminated by the runner instead of exiting on its own).
    /// </summary>
    public class ExecutionWithExitCodeException : ExecutionException
    {
        public int ExitCode { get; }

        public ExecutionWithExitCodeException(int exitCode)
            : this(exitCode, processErrorOutput: null, isProcessOutputCaptured: false)
        {
        }

        public ExecutionWithExitCodeException(int exitCode, string processErrorOutput, bool isProcessOutputCaptured)
            : this(exitCode, detail: null, processErrorOutput: processErrorOutput, isProcessOutputCaptured: isProcessOutputCaptured)
        {
        }

        /// <param name="detail">What this particular failure was. The exit code is stated by this class, so it must not be repeated here.</param>
        protected ExecutionWithExitCodeException(int exitCode, string detail, string processErrorOutput, bool isProcessOutputCaptured)
            : base(BuildMessage(exitCode, detail), processErrorOutput, isProcessOutputCaptured)
        {
            ExitCode = exitCode;
        }

        static string BuildMessage(int exitCode, string detail)
        {
            var exitCodeStatement = $"The process exited with code {exitCode}";

            return string.IsNullOrEmpty(detail)
                ? exitCodeStatement
                : $"{exitCodeStatement}. {detail}";
        }
    }
}
