using System;

namespace Orbital.Core
{
    /// <summary>
    /// Incremental-game number formatting: 950, 1.2K, 3.4M, 5.6B, 7.8T, then 1.0e15.
    /// <see cref="Write"/> writes into a char buffer without allocating (used by the UI every update);
    /// <see cref="Format"/> returns a string (logs, tests, one-off labels).
    /// </summary>
    public static class NumberFormatter
    {
        private static readonly char[] Suffixes = { '\0', 'K', 'M', 'B', 'T' };

        public static string Format(double value)
        {
            var buf = new char[32];
            int len = Write(value, buf, 0);
            return new string(buf, 0, len);
        }

        /// <summary>A duration as minutes and seconds: 4:07.</summary>
        public static string Clock(double seconds)
        {
            long s = (long)Math.Max(0, Math.Ceiling(seconds - 1e-6));
            return s / 60 + ":" + (s % 60).ToString("00");
        }

        /// <summary>Writes the formatted number at <paramref name="pos"/>; returns the new end position.</summary>
        public static int Write(double value, char[] buf, int pos)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) { buf[pos++] = '?'; return pos; }
            if (value < 0) { buf[pos++] = '-'; value = -value; }

            if (value < 1000)
            {
                // Whole numbers below 1000; one decimal under 10 so small rates (0.5/s) stay readable.
                if (value < 10 && value != Math.Floor(value))
                    return WriteFixed1(value, buf, pos);
                return WriteInt((long)Math.Floor(value + 1e-9), buf, pos);
            }

            int tier = 0;
            while (value >= 999.95 && tier < Suffixes.Length - 1) { value /= 1000; tier++; }
            if (value >= 999.95)
            {
                // Beyond trillions: scientific notation, e.g. 1.2e15.
                int exp = 3 * tier;
                while (value >= 10) { value /= 10; exp++; }
                pos = WriteFixed1(value, buf, pos);
                buf[pos++] = 'e';
                return WriteInt(exp, buf, pos);
            }
            pos = value < 100 ? WriteFixed1(value, buf, pos) : WriteInt((long)Math.Floor(value), buf, pos);
            buf[pos++] = Suffixes[tier];
            return pos;
        }

        /// <summary>Writes a non-negative value with exactly one decimal, truncated (1.29 -> 1.2).</summary>
        public static int WriteFixed1(double value, char[] buf, int pos)
        {
            long tenths = (long)Math.Floor(value * 10 + 1e-6);
            pos = WriteInt(tenths / 10, buf, pos);
            buf[pos++] = '.';
            buf[pos++] = (char)('0' + (int)(tenths % 10));
            return pos;
        }

        public static int WriteInt(long value, char[] buf, int pos)
        {
            if (value < 0) { buf[pos++] = '-'; value = -value; }
            if (value == 0) { buf[pos++] = '0'; return pos; }
            int start = pos;
            while (value > 0) { buf[pos++] = (char)('0' + (int)(value % 10)); value /= 10; }
            Array.Reverse(buf, start, pos - start);
            return pos;
        }
    }
}
