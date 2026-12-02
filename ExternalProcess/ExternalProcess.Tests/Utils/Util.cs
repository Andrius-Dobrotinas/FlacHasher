using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Andy
{
    static class Util
    {
        public static byte[] Read(Stream stream)
        {
            using (var testStream = new MemoryStream())
            {
                stream.CopyTo(testStream);
                return testStream.ToArray();
            }
        }

        public static byte[] Read(Stream stream, CancellationToken cancellation)
        {
            using (var testStream = new MemoryStream())
            {
                stream.CopyToAsync(testStream, cancellation).GetAwaiter().GetResult();
                return testStream.ToArray();
            }
        }

        /// <summary>
        /// Same as <see cref="Read(Stream)"/>, except it calls <see cref="Stream.Read(byte[], int, int)"/> itself instead of going through <see cref="Stream.CopyTo(Stream)"/>.
        /// CopyTo checks up front whether the stream can be read, so a stream that gets closed before the first read fails there with a different exception
        /// than the one a read that's already waiting gets.
        /// </summary>
        /// <param name="beforeFirstRead">Called right before the first read, for whoever needs to know the reading is about to start.</param>
        public static byte[] ReadDirectly(Stream stream, Action beforeFirstRead = null)
        {
            using (var result = new MemoryStream())
            {
                var buffer = new byte[64];
                beforeFirstRead?.Invoke();

                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    result.Write(buffer, 0, count);
                }
                return result.ToArray();
            }
        }
    }
}
