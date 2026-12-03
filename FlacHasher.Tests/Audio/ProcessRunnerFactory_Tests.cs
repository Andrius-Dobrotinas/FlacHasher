using Andy.Cmd.Parameter;
using FluentAssertions;
using NUnit.Framework;
using System.Reflection;

namespace Andy.FlacHash.Application.Audio
{
    public class ProcessRunnerFactory_Tests
    {
        /// <summary>
        /// The setting is in KiB but gets converted to bytes, and it's the byte count that has to fit in an int.
        /// </summary>
        [TestCase(2_097_152, TestName = "{m}(2,097,152 KiB - the smallest size that doesn't fit)")]
        [TestCase(4_194_305, TestName = "{m}(4,194,305 KiB - wraps around to 1 KiB, which looks valid)")]
        public void When_TheErrorOutputSize_InBytes_DoesNotFit_InAnInt__Must_Reject_It_AsAConfigurationError(int maxSizeKb)
        {
            Action act = () => ProcessRunnerFactory.ToErrorOutputBytes(maxSizeKb);

            act.Should().Throw<ConfigurationException>()
                .WithMessage("*DecoderInfoOutputMaxSizeKb*", "the user has to be told which setting to fix");
        }

        /// <summary>
        /// Checks that the range on the setting agrees with what ProcessRunnerFactory accepts.
        /// </summary>
        [Test]
        public void The_SettingsRange_Must_Match_WhatTheFactoryAccepts()
        {
            var range = typeof(ApplicationSettings).GetProperty(nameof(ApplicationSettings.DecoderInfoOutputMaxSizeKb))!
                .GetCustomAttribute<ValueRangeAttribute>();

            range.Should().NotBeNull();
            foreach (var value in new[] { range!.Min - 1, range.Min, range.Max, range.Max + 1 })
            {
                bool accepted;
                try { ProcessRunnerFactory.ToErrorOutputBytes(value); accepted = true; }
                catch (ConfigurationException) { accepted = false; }

                range.IsInRange(value).Should().Be(accepted, $"for {value}");
            }
        }

        [Test]
        public void When_TheErrorOutputSize_IsTheLargest_ThatFits__Must_Convert_It_ToBytes()
        {
            var result = ProcessRunnerFactory.ToErrorOutputBytes(2_097_151);

            result.Should().Be(2_147_482_624);
        }
    }
}
