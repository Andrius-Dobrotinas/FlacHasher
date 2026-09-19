using Andy.Cmd;
using Andy.Cmd.Parameter;
using Andy.ExternalProcess;
using Andy.FlacHash.Application.Audio;
using Andy.IO;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace Andy.FlacHash.Application.Cmd
{
    public class Program
    {
        const string settingsFileName = "settings.ini";
        static bool showProcessRealtimeOutput = false;
        static string HelpMessage = $"For info on how to use this, run \"{CmdlineParameterNames.ModeHelp}\" command";

        static int Main(string[] args)
        {
            bool lowercaseParams = true;
            InitialParams initialCmdlineParams;
            MasterParameters settings;

            var parameterReader = ParameterReader.Build();
            try
            {
                var argumentDictionary = ArgumentSplitter.GetArguments(args, paramNamesToLowercase: lowercaseParams);
                initialCmdlineParams = parameterReader.GetParameters<InitialParams>(argumentDictionary, inLowercase: lowercaseParams);

                if (!argumentDictionary.Any())
                {
                    WriteUserLine(HelpMessage);
                    return (int)ReturnValue.ArgumentNotProvided;
                }

                if (initialCmdlineParams.IsHelp)
                {
                    PrintHelp(initialCmdlineParams.IsVerification ?? false);
                    return 0;
                }

                IDictionary<string, string[]> settingsFileParams;
                try
                {
                    var settingsFile = new FileInfo(settingsFileName);
                    settingsFileParams = SettingsFile.ReadIniFile(settingsFile, initialCmdlineParams.Profile, initialCmdlineParams.DecoderProfile, initialCmdlineParams.HashingProfile)
                        .ToDictionary(x => lowercaseParams ? x.Key.ToLowerInvariant() : x.Key, x => new[] { x.Value });
                }
                catch (Exception e)
                {
                    WriteUserLine($"Failure reading a settings file. {e.Message}");
                    return (int)ReturnValue.SettingsReadingFailure;
                }

                var paramTypes = initialCmdlineParams.IsVerification ?? false
                    ? new[] { typeof(VerificationParameters), typeof(InitialParams) }
                    : new[] { typeof(HashingParameters), typeof(InitialParams) };
                ParameterReader.ThrowOnUnexpectedArguments<CmdLineParameterAttribute>(argumentDictionary.Keys, paramTypes, caseInsensitive: lowercaseParams);

                var allParams = argumentDictionary.Concat(settingsFileParams)
                    .ToDictionary(x => x.Key, x => x.Value);

                settings = initialCmdlineParams.IsVerification ?? false
                    ? parameterReader.GetParameters<VerificationParameters>(allParams, inLowercase: lowercaseParams)
                    : parameterReader.GetParameters<HashingParameters>(allParams, inLowercase: lowercaseParams);
            }
            catch (ParameterMissingException e)
            {
                return WriteParameterErrorAndReturnExitCode(e);
            }
            catch (ParameterGroupException e)
            {
                var parameterMetadata = e.Parameters.Select(x => Metadata.GetParameterMetadata<ParameterAttribute>(x.DeclaringType, x));
                var paramsString = string.Join(", ", parameterMetadata.Select(x => x.DisplayName));
                WriteUserLine(e.Message);
                WriteUserLine($"Relevant parameters: {paramsString}");
                WriteUserLine(HelpMessage);
                return (int)ReturnValue.ArgumentError;
            }
            catch (ParameterException e)
            {
                WriteUserLine(e.Message);
                WriteUserLine(HelpMessage);
                return (int)ReturnValue.ArgumentError;
            }

            try
            {
                // For console output, this is only relevant when the process is actually running
                showProcessRealtimeOutput = settings.PrintDecoderOutputInRealTime;

                var cancellation = new CancellationTokenSource();
                Console.CancelKeyPress += (object sender, ConsoleCancelEventArgs e) =>
                {
                    e.Cancel = true;
                    cancellation.Cancel();
                };

                FileInfo decoderFile = AudioDecoder.ResolveDecoderOrThrow(settings.DecoderExe);

                WriteUserLine($"Hash algorithm: {settings.HashAlgorithm}");

                var processRunner = FlacHash.Application.Audio.ProcessRunnerFactory.Build(settings, showProcessRealtimeOutput);

                var decoderParams = AudioDecoder.GetDefaultDecoderParametersIfEmpty(settings.DecoderParameters, decoderFile);
                FlacHash.Audio.IAudioFileDecoder decoder = AudioDecoder.Build(decoderFile, processRunner, decoderParams);
                var fileSearch = new FileSearch(settings.FileLookupIncludeHidden);

                if (initialCmdlineParams.IsVerification ?? false)
                {
                    Verification.Verify((VerificationParameters)settings, decoder, fileSearch, cancellation.Token);
                }
                else
                {
                    Hashing.ComputeHashes(decoder, (HashingParameters)settings, showProcessRealtimeOutput, fileSearch, cancellation.Token);
                }
            }
            catch (ConfigurationException e)
            {
                WriteUserLine(e.Message);
                return (int)ReturnValue.ConfigurationError;
            }
            catch (LaunchException e)
            {
                WriteUserLine($"The decoder \"{settings.DecoderExe}\" could not be started. {e.Message}");
                return (int)ReturnValue.DecoderLaunchFailure;
            }
            catch (FlacHash.Audio.GenericDecoderException e)
            {
                WriteUserLine(e.Message);

                // With the process' own output already relayed to the console, it has already been seen as it happened
                if (e is FlacHash.Audio.DecoderException processFailure && !showProcessRealtimeOutput)
                    WriteUserLine($"Decoder output:\n{processFailure.ActualException.ProcessErrorOutput}");

                WriteUserLine($"Possible reasons: {DecoderExceptionReporting.GetPossibleReason(e)}");

                return (int)ReturnValue.ExecutionFailure;
            }
            // Both are a failure to reading input on this application's end, as opposed to decoder failing to process it
            catch (Exception e) when (e is FlacHash.Audio.InputFileNotFoundException or FlacHash.Audio.InputReadingException)
            {
                WriteUserLine(e.Message);
                return (int)ReturnValue.InputReadingFailure;
            }
            catch (OperationCanceledException)
            {
                WriteUserLine("The operation was cancelled");
                return (int)ReturnValue.Cancellation;
            }
            catch (InputFileMissingException e)
            {
                WriteUserLine(e.Message);
                return (int)ReturnValue.NoFilesToProcess;
            }
            catch (ParameterMissingException e)
            {
                return WriteParameterErrorAndReturnExitCode(e);
            }
            catch (Exception e)
            {
                WriteUserLine(e.Message);
                return (int)ReturnValue.ExecutionFailure;
            }

            WriteUserLine("Done!");
            return (int)ReturnValue.Success;
        }

        static void PrintHelp(bool isVerification)
        {
            var helpCmdText = Help.GetTextResource(Assembly.GetExecutingAssembly(), "help.txt");

            var sb = new StringBuilder(helpCmdText);

            var (sharedDecoderProperties, sharedOpSpecificProperties, sharedMiscProperties) = Help.GetPropertiesByParameterPurpose<MasterParameters>();
            var sharedParamProperties = sharedDecoderProperties.Concat(sharedMiscProperties).ToList();

            sb.Replace("{HASHING_PARAMS}", Help.GetOperationAndMiscParameterString<HashingParameters, ParameterAttribute>(sharedParamProperties));
            sb.Replace("{VERIFICATION_PARAMS}", Help.GetOperationAndMiscParameterString<VerificationParameters, ParameterAttribute>(sharedParamProperties));
            sb.Replace("{DECODER_CONFIG}", Help.GetParameterString<MasterParameters, ParameterAttribute>(sharedDecoderProperties, sharedMiscProperties));

            sb.Replace("{SETTINGS_FILE_NAME}", Program.settingsFileName);

            WriteUserLine(sb.ToString());
        }

        static void WriteUserLine(string text)
        {
            if (showProcessRealtimeOutput)
            {
                Console.Error.WriteLine("");
                Console.Error.WriteLine("");
            }
            Console.Error.WriteLine(text);
        }

        static int WriteParameterErrorAndReturnExitCode(ParameterMissingException e)
        {
            var property = Metadata.GetParameterMetadata<ParameterAttribute>(e.ParameterProperty.DeclaringType, e.ParameterProperty);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(e.Message);
            sb.AppendLine();
            sb.AppendLine($"Provide the configuration for \"{property.DisplayName}\" via:");
            sb.AppendLine(string.Join(", ", property.Sources.Select(x => $"{x.Name}")));
            sb.AppendLine();
            sb.AppendLine(HelpMessage);
            WriteUserLine(sb.ToString());
            return (int)ReturnValue.ArgumentNotProvided;
        }
    }
}