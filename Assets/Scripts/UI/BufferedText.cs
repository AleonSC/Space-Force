using Orbital.Core;
using TMPro;

namespace Orbital.UI
{
    /// <summary>
    /// Wraps a TMP text with a reusable <see cref="CharBuffer"/>. Build text with <see cref="Begin"/>,
    /// then <see cref="Commit"/>: the TMP mesh is only rebuilt when the characters actually changed,
    /// and no strings are allocated.
    /// </summary>
    public sealed class BufferedText
    {
        public readonly TMP_Text Target;
        private readonly CharBuffer _buffer;
        private readonly char[] _last;
        private int _lastLength = -1;

        public BufferedText(TMP_Text target, int capacity = 256)
        {
            Target = target;
            _buffer = new CharBuffer(capacity);
            _last = new char[capacity];
        }

        public CharBuffer Begin() => _buffer.Clear();

        public void Commit()
        {
            int len = _buffer.Length;
            if (len == _lastLength)
            {
                bool same = true;
                for (int i = 0; i < len; i++)
                    if (_last[i] != _buffer.Chars[i]) { same = false; break; }
                if (same) return;
            }
            System.Array.Copy(_buffer.Chars, _last, len);
            _lastLength = len;
            Target.SetCharArray(_buffer.Chars, 0, len);
        }
    }
}
