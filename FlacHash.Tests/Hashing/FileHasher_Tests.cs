using Andy.ExternalProcess;
using Andy.FlacHash.Audio;
using Andy.FlacHash.Crypto;
using Moq;
using NUnit.Framework;
using System.IO;
using System.Threading;

namespace Andy.FlacHash.Hashing
{
    public class FileHasher_Tests
    {
        [Test]
        public void When_the_file_cannot_be_read_while_it_is_being_fed_to_the_decoder__Must_report_a_failure_to_read_that_file()
        {
            var file = new FileInfo("input.flac");
            var readFailure = new System.IO.IOException("The specified network name is no longer available");
            var decoder = Decoder_Whose_Output_Fails_With(file, new InputSourceException(readFailure));
            var target = new FileHasher(decoder, new Hasher(Algorithm.MD5));

            var exception = Assert.Throws<InputReadingException>(() => target.ComputeHash(file, CancellationToken.None));

            Assert.That(exception.File, Is.SameAs(file));
            Assert.That(exception.InnerException, Is.SameAs(readFailure), "must carry the actual read error");
        }

        private static IAudioFileDecoder Decoder_Whose_Output_Fails_With(FileInfo file, System.Exception failure)
        {
            var processOutput = new Mock<Stream>();
            processOutput.Setup(x => x.Read(It.IsAny<byte[]>(), It.IsAny<int>(), It.IsAny<int>())).Throws(failure);

            var decoder = new Mock<IAudioFileDecoder>();
            decoder.Setup(x => x.Read(file, It.IsAny<CancellationToken>())).Returns(new DecoderStream(processOutput.Object));
            return decoder.Object;
        }
    }
}
