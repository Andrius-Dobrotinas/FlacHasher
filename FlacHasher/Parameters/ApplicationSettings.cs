using Andy.Cmd.Parameter;
using Andy.FlacHash.Crypto;
using System;
using System.Collections.Generic;

namespace Andy.FlacHash.Application
{
    public class ApplicationSettings
    {
        public static class ConfigurationFacet
        {
            public const string Verification = "HashVerification";
            public const string Hashing = "Hashing";
            public const string Decoder = "AudioDecoder";
        }

        [CmdLineParameter(CmdlineParameterNames.ProcessExitTimeoutMs, Order = 0)]
        [IniEntry(nameof(ProcessExitTimeoutMs), Order = 1)]
        [Optional(defaultValue: 1000)]
        [ParameterDescription("The maximum amount of time (in milliseconds) to wait for the decoder process to exit after it has finished outputting decoded audio. If it doesn't exit by then, it gets terminated and the file is reported as failed, because there's no way to tell whether the decoder finished the job.")]
        [ConfigurationFacet(ConfigurationFacet.Decoder)]
        public int ProcessExitTimeoutMs { get; set; }

        // TODO: document: -1 for no timeout
        [CmdLineParameter(CmdlineParameterNames.ProcessTimeoutSec, Order = 0)]
        [IniEntry(nameof(ProcessTimeoutSec), Order = 1)]
        [Optional(defaultValue: 180)]
        [ParameterDescription("The maximum amount of time (in seconds) an Audio decoder is allowed to take to decode a file. This is useful for situations where something goes wrong and the decoder stops responding and needs to be murdered. No timeout: -1")]
        [ConfigurationFacet(ConfigurationFacet.Decoder)]
        public int ProcessTimeoutSec { get; set; }

        [IniEntry(nameof(ProcessStartDelayMs))]
        [Optional(defaultValue: 100)]
        [ParameterDescription("Amount of extra time to give the decoder process to start up before feeding it data. If the process is not ready to receive data, that can result in an error. Normally, this is not an issue.")]
        [ConfigurationFacet(ConfigurationFacet.Decoder)]
        public int ProcessStartDelayMs { get; set; }

        [IniEntry(nameof(DecoderInfoOutputMaxSizeKb))]
        [Optional(defaultValue: Audio.ProcessRunnerFactory.DefaultInfoOutputSizeKb)]
        [ValueRange(Audio.ProcessRunnerFactory.NoLimit, Audio.ProcessRunnerFactory.MaxInfoOutputSizeKb)]
        [ParameterDescription("How much of the decoder's information output (which is where it reports errors) to keep (in kb) for the purposes of reporting failures -- from the end of the output. {0} for the default ({1} kb), {2} for no limit, at most {3}",
            Audio.ProcessRunnerFactory.UseDefaultSize, Audio.ProcessRunnerFactory.DefaultInfoOutputSizeKb, Audio.ProcessRunnerFactory.NoLimit, Audio.ProcessRunnerFactory.MaxInfoOutputSizeKb)]
        [ConfigurationFacet(ConfigurationFacet.Decoder)]
        public int DecoderInfoOutputMaxSizeKb { get; set; }

        [OperationInstanceConfiguration]
        [CmdLineParameter(CmdlineParameterNames.HashAlgorithm, Order = 0)]
        [IniEntry(nameof(HashAlgorithm), Order = 1)]
        [Optional(defaultValue: Defaults.HashAlgorithm)]
        [ParameterDescription($"Available options: {nameof(Algorithm.MD5)}, {nameof(Algorithm.SHA1)}, {nameof(Algorithm.SHA256)}, {nameof(Algorithm.SHA512)}")]
        [FrontAndCenterParam]
        public Algorithm HashAlgorithm { get; set; }

        [CmdLineParameter(CmdlineParameterNames.FileLookupIncludeHidden, Order = 0)]
        [IniEntry(nameof(FileLookupIncludeHidden), Order = 1)]
        [Optional(defaultValue: false)]
        [ParameterDescription("Whether to include hidden files when scanning a directory")]
        public bool FileLookupIncludeHidden { get; set; }

        public const string ProfileKey = "Profile";
        public const string DecoderProfileKey = "Profile.Decoder";
        public const string HashingProfileKey = "Profile.Hashing";
        public const string DecoderSectionPrefix = "Decoder";
        public const string DefaultDecoderSection = "";
        public const string HashingSectionPrefix = "Hashing";
        public const string DefaultHashingSection = "";

        public static class Defaults
        {
            public const Algorithm HashAlgorithm = Algorithm.MD5;
            public const string HashfileExtension = "hash";
        }
    }
}