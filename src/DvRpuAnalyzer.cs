using System;
using System.IO;

namespace Emby.DvFelDetector
{
    public enum DvP7LayerType
    {
        Unknown = 0,
        Fel = 1,
        Mel = 2,
        NotProfile7 = 3
    }

    public readonly struct DvRpuHeaderInfo
    {
        public byte RpuType { get; }
        public ushort RpuFormat { get; }
        public byte VdrRpuProfile { get; }
        public byte VdrRpuLevel { get; }
        public bool ElSpatialResamplingFilterFlag { get; }
        public bool DisableResidualFlag { get; }

        public DvRpuHeaderInfo(
            byte rpuType,
            ushort rpuFormat,
            byte vdrRpuProfile,
            byte vdrRpuLevel,
            bool elSpatialResamplingFilterFlag,
            bool disableResidualFlag)
        {
            RpuType = rpuType;
            RpuFormat = rpuFormat;
            VdrRpuProfile = vdrRpuProfile;
            VdrRpuLevel = vdrRpuLevel;
            ElSpatialResamplingFilterFlag = elSpatialResamplingFilterFlag;
            DisableResidualFlag = disableResidualFlag;
        }
    }

    /// <summary>
    /// Pure-C# Dolby Vision HEVC RPU NAL unit scanner and header parser.
    /// Locates HEVC UNSPEC62 (0x7C 0x01) + RPU prefix (0x19), removes emulation prevention
    /// bytes (00 00 03 -> 00 00), and parses RpuDataHeader per ETSI TS 103 572 / dovi_tool.
    /// </summary>
    public static class DvRpuAnalyzer
    {
        private const int ChunkSize = 256 * 1024;
        private const int OverlapSize = 128;

        public static DvP7LayerType AnalyzeFile(string filePath, int maxMegabytes = 8)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return DvP7LayerType.Unknown;
            }

            long maxBytes = Math.Max(1, Math.Min(maxMegabytes, 64)) * 1024L * 1024L;
            int felVotes = 0;
            int melVotes = 0;
            int otherVotes = 0;

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, ChunkSize))
            {
                byte[] buffer = new byte[ChunkSize + OverlapSize];
                int carry = 0;
                long totalRead = 0;

                while (totalRead < maxBytes)
                {
                    int toRead = (int)Math.Min(ChunkSize, maxBytes - totalRead);
                    int read = fs.Read(buffer, carry, toRead);
                    if (read <= 0)
                    {
                        break;
                    }

                    totalRead += read;
                    int validLen = carry + read;

                    // Scan for HEVC NAL_UNSPEC62 (0x7C 0x01) followed by Dolby Vision RPU prefix (0x19)
                    int scanLimit = validLen - 32;
                    for (int i = 0; i < scanLimit; i++)
                    {
                        if (buffer[i] == 0x7C && buffer[i + 1] == 0x01 && buffer[i + 2] == 0x19)
                        {
                            if (TryParseRpuHeader(buffer, i + 3, Math.Min(64, validLen - (i + 3)), out var hdr))
                            {
                                if (hdr.VdrRpuProfile == 1 && hdr.ElSpatialResamplingFilterFlag)
                                {
                                    if (!hdr.DisableResidualFlag)
                                    {
                                        felVotes++;
                                    }
                                    else
                                    {
                                        melVotes++;
                                    }
                                }
                                else
                                {
                                    otherVotes++;
                                }

                                // 3 consistent votes is plenty to be certain
                                if (felVotes >= 3)
                                {
                                    return DvP7LayerType.Fel;
                                }
                                if (melVotes >= 3)
                                {
                                    return DvP7LayerType.Mel;
                                }
                                if (otherVotes >= 3 && felVotes == 0 && melVotes == 0)
                                {
                                    return DvP7LayerType.NotProfile7;
                                }
                            }
                        }
                    }

                    carry = Math.Min(OverlapSize, validLen);
                    if (carry > 0)
                    {
                        Buffer.BlockCopy(buffer, validLen - carry, buffer, 0, carry);
                    }
                }
            }

            if (felVotes > 0 && felVotes >= melVotes)
            {
                return DvP7LayerType.Fel;
            }
            if (melVotes > 0)
            {
                return DvP7LayerType.Mel;
            }
            if (otherVotes > 0)
            {
                return DvP7LayerType.NotProfile7;
            }

            return DvP7LayerType.Unknown;
        }

        public static bool TryParseRpuHeader(byte[] source, int offset, int length, out DvRpuHeaderInfo header)
        {
            header = default;
            if (source == null || length < 12)
            {
                return false;
            }

            // Remove HEVC emulation prevention bytes (0x00 0x00 0x03 -> 0x00 0x00)
            byte[] rbsp = new byte[length];
            int rbspLen = 0;
            int zeroCount = 0;
            for (int i = 0; i < length; i++)
            {
                byte b = source[offset + i];
                if (zeroCount == 2 && b == 0x03)
                {
                    zeroCount = 0;
                    continue;
                }

                rbsp[rbspLen++] = b;
                zeroCount = (b == 0x00) ? zeroCount + 1 : 0;
            }

            var br = new BitReader(rbsp, rbspLen);

            if (!br.TryReadBits(6, out uint rpuType) || rpuType != 2)
            {
                return false;
            }

            if (!br.TryReadBits(11, out uint rpuFormat))
            {
                return false;
            }

            if (!br.TryReadBits(4, out uint vdrRpuProfile))
            {
                return false;
            }

            if (!br.TryReadBits(4, out uint vdrRpuLevel))
            {
                return false;
            }

            if (!br.TryReadBit(out bool vdrSeqInfoPresentFlag) || !vdrSeqInfoPresentFlag)
            {
                return false;
            }

            // chroma_resampling_explicit_filter_flag
            if (!br.TryReadBit(out _))
            {
                return false;
            }

            if (!br.TryReadBits(2, out uint coeffDataType) || coeffDataType > 1)
            {
                return false;
            }

            if (coeffDataType == 0)
            {
                if (!br.TryReadUe(out ulong coeffLog2Denom) || coeffLog2Denom > 32)
                {
                    return false;
                }
            }

            // vdr_rpu_normalized_idc (2 bits) + bl_video_full_range_flag (1 bit)
            if (!br.TryReadBits(2, out _) || !br.TryReadBit(out _))
            {
                return false;
            }

            bool elSpatialResamplingFilterFlag = false;
            bool disableResidualFlag = true;

            if ((rpuFormat & 0x700) == 0)
            {
                if (!br.TryReadUe(out ulong blBitDepthMinus8) || blBitDepthMinus8 > 8)
                {
                    return false;
                }

                if (!br.TryReadUe(out _)) // el_bit_depth_minus8 (+ ext_mapping_idc)
                {
                    return false;
                }

                if (!br.TryReadUe(out ulong vdrBitDepthMinus8) || vdrBitDepthMinus8 > 8)
                {
                    return false;
                }

                // spatial_resampling_filter_flag
                if (!br.TryReadBit(out _))
                {
                    return false;
                }

                // reserved_zero_3bits must be 0
                if (!br.TryReadBits(3, out uint reservedZero) || reservedZero != 0)
                {
                    return false;
                }

                if (!br.TryReadBit(out elSpatialResamplingFilterFlag))
                {
                    return false;
                }

                if (!br.TryReadBit(out disableResidualFlag))
                {
                    return false;
                }
            }

            header = new DvRpuHeaderInfo(
                (byte)rpuType,
                (ushort)rpuFormat,
                (byte)vdrRpuProfile,
                (byte)vdrRpuLevel,
                elSpatialResamplingFilterFlag,
                disableResidualFlag);

            return true;
        }

        private ref struct BitReader
        {
            private readonly byte[] _data;
            private readonly int _totalBits;
            private int _bitPos;

            public BitReader(byte[] data, int length)
            {
                _data = data;
                _totalBits = length * 8;
                _bitPos = 0;
            }

            public bool TryReadBit(out bool value)
            {
                if (_bitPos >= _totalBits)
                {
                    value = false;
                    return false;
                }

                int byteIdx = _bitPos >> 3;
                int bitIdx = 7 - (_bitPos & 7);
                _bitPos++;
                value = ((_data[byteIdx] >> bitIdx) & 1) != 0;
                return true;
            }

            public bool TryReadBits(int count, out uint value)
            {
                value = 0;
                if (_bitPos + count > _totalBits)
                {
                    return false;
                }

                for (int i = 0; i < count; i++)
                {
                    if (!TryReadBit(out bool bit))
                    {
                        return false;
                    }
                    value = (value << 1) | (bit ? 1u : 0u);
                }

                return true;
            }

            public bool TryReadUe(out ulong value)
            {
                value = 0;
                int leadingZeros = 0;
                while (true)
                {
                    if (!TryReadBit(out bool bit))
                    {
                        return false;
                    }
                    if (bit)
                    {
                        break;
                    }
                    leadingZeros++;
                    if (leadingZeros > 31)
                    {
                        return false;
                    }
                }

                if (leadingZeros == 0)
                {
                    value = 0;
                    return true;
                }

                if (!TryReadBits(leadingZeros, out uint suffix))
                {
                    return false;
                }

                value = ((1UL << leadingZeros) - 1UL) + suffix;
                return true;
            }
        }
    }
}
