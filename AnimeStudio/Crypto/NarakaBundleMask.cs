using System;
using System.Buffers.Binary;

namespace AnimeStudio
{
    internal static class NarakaBundleMask
    {
        private const ulong Increment = 0x9E3779B97F4A7C15;

        internal static ulong GetSeed(long bundleSize, uint compressedInfoSize, uint uncompressedInfoSize)
        {
            var infoSizes = ((ulong)compressedInfoSize << 24) ^ uncompressedInfoSize;
            return Mix(unchecked(((ulong)bundleSize ^ (infoSizes << 17) ^ Increment) + Increment));
        }

        internal static void DecodeDirectory(Span<byte> data, ulong seed)
        {
            // The directory feeds each mixed word back into the next step.
            for (var offset = 0; offset < data.Length; offset += sizeof(ulong))
            {
                seed = Mix(unchecked(seed + Increment));
                XorWord(data[offset..], seed);
            }
        }

        internal static void DecodeBlock(Span<byte> data, ulong seed, long pageOffset)
        {
            // Data pages use independent streams so they can be read in any order.
            data = data[..Math.Min(data.Length, 0x80)];
            var pageSeed = Mix(unchecked(((ulong)pageOffset * Increment ^ seed) + Increment));
            for (var offset = 0; offset < data.Length; offset += sizeof(ulong))
            {
                pageSeed = unchecked(pageSeed + Increment);
                XorWord(data[offset..], Mix(pageSeed));
            }
        }

        private static ulong Mix(ulong value)
        {
            value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9);
            value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EB);
            return value ^ (value >> 31);
        }

        private static void XorWord(Span<byte> data, ulong mask)
        {
            if (data.Length >= sizeof(ulong))
            {
                BinaryPrimitives.WriteUInt64LittleEndian(data, BinaryPrimitives.ReadUInt64LittleEndian(data) ^ mask);
                return;
            }
            for (var i = 0; i < data.Length; i++) data[i] ^= (byte)(mask >> (8 * i));
        }
    }
}
