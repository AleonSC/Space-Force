namespace Orbital.Core
{
    /// <summary>
    /// Reusable char buffer for building UI text without allocating strings each update.
    /// Pass <see cref="Chars"/>/<see cref="Length"/> to TMP_Text.SetCharArray.
    /// Appends past capacity are silently truncated.
    /// </summary>
    public sealed class CharBuffer
    {
        public readonly char[] Chars;
        public int Length;

        public CharBuffer(int capacity = 256) { Chars = new char[capacity]; }

        public CharBuffer Clear() { Length = 0; return this; }

        public CharBuffer Append(string s)
        {
            if (s == null) return this;
            for (int i = 0; i < s.Length && Length < Chars.Length; i++) Chars[Length++] = s[i];
            return this;
        }

        public CharBuffer Append(char c)
        {
            if (Length < Chars.Length) Chars[Length++] = c;
            return this;
        }

        /// <summary>Appends a large-number formatted value (1.2K etc.).</summary>
        public CharBuffer AppendNumber(double value)
        {
            if (Length + 24 > Chars.Length) return this;
            Length = NumberFormatter.Write(value, Chars, Length);
            return this;
        }

        public CharBuffer AppendInt(long value)
        {
            if (Length + 21 > Chars.Length) return this;
            Length = NumberFormatter.WriteInt(value, Chars, Length);
            return this;
        }

        /// <summary>Appends a duration as minutes and seconds, e.g. 247 -> "4:07".</summary>
        public CharBuffer AppendClock(double seconds)
        {
            long s = (long)System.Math.Max(0, System.Math.Ceiling(seconds - 1e-6));
            AppendInt(s / 60).Append(':');
            if (s % 60 < 10) Append('0');
            return AppendInt(s % 60);
        }

        /// <summary>Appends a 0..1 fraction as a whole percent, e.g. 0.374 -> "37%".</summary>
        public CharBuffer AppendPercent(double fraction)
        {
            if (Length + 22 > Chars.Length) return this;
            Length = NumberFormatter.WriteInt((long)System.Math.Round(fraction * 100), Chars, Length);
            return Append('%');
        }

        public CharBuffer AppendFixed1(double value)
        {
            if (Length + 24 > Chars.Length) return this;
            if (value < 0) { Append('-'); value = -value; }
            Length = NumberFormatter.WriteFixed1(value, Chars, Length);
            return this;
        }

        public CharBuffer AppendFixed2(double value) => AppendFixed(value, 2);
        public CharBuffer AppendFixed3(double value) => AppendFixed(value, 3);

        /// <summary>Fixed-point with the given number of decimals (rounded), no allocations.</summary>
        public CharBuffer AppendFixed(double value, int decimals)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return Append(double.IsNaN(value) ? "NaN" : "inf");
            if (value < 0) { Append('-'); value = -value; }
            long scale = 1;
            for (int i = 0; i < decimals; i++) scale *= 10;
            long n = (long)System.Math.Round(value * scale);
            AppendInt(n / scale);
            if (decimals == 0) return this;
            Append('.');
            long frac = n % scale;
            for (long d = scale / 10; d > 0; d /= 10) Append((char)('0' + (frac / d) % 10));
            return this;
        }

        /// <summary>Scientific notation with two decimals ("-3.95e-01"), "0" for zero.</summary>
        public CharBuffer AppendSci(double value)
        {
            if (value == 0) return Append('0');
            if (double.IsNaN(value) || double.IsInfinity(value)) return Append(double.IsNaN(value) ? "NaN" : "inf");
            if (value < 0) { Append('-'); value = -value; }
            int exp = (int)System.Math.Floor(System.Math.Log10(value));
            double mant = value / System.Math.Pow(10, exp);
            if (mant >= 9.995) { mant /= 10; exp++; }
            AppendFixed(mant, 2).Append('e').Append(exp < 0 ? '-' : '+');
            int e = System.Math.Abs(exp);
            if (e < 10) Append('0');
            return AppendInt(e);
        }

        public override string ToString() => new string(Chars, 0, Length);
    }
}
