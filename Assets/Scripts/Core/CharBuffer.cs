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

        public override string ToString() => new string(Chars, 0, Length);
    }
}
