using System;
using System.Collections.Generic;
using System.Globalization;

namespace HandsLiftedApp.Data.Data.Models.Types
{
    /// <summary>
    /// A plain 32-bit ARGB colour: the UI-free replacement for <c>Avalonia.Media.Color</c> in the data models.
    /// Parses and prints the same text Avalonia did (named colours, <c>#rgb</c>, <c>#argb</c>, <c>#rrggbb</c>,
    /// <c>#aarrggbb</c>), so saved playlists and themes keep loading and are written unchanged.
    /// </summary>
    public readonly struct ArgbColor : IEquatable<ArgbColor>
    {
        private readonly uint _argb;

        public ArgbColor(uint argb) { _argb = argb; }

        public byte A => (byte)(_argb >> 24);
        public byte R => (byte)(_argb >> 16);
        public byte G => (byte)(_argb >> 8);
        public byte B => (byte)_argb;

        public static ArgbColor FromArgb(byte a, byte r, byte g, byte b) =>
            new((uint)(a << 24 | r << 16 | g << 8 | b));

        public static ArgbColor FromUInt32(uint argb) => new(argb);

        public uint ToUInt32() => _argb;

        // The two colours the models use as defaults/fallbacks. Note Transparent is #00FFFFFF (as in Avalonia), not default.
        public static ArgbColor Black => new(0xFF000000);
        public static ArgbColor White => new(0xFFFFFFFF);
        public static ArgbColor Transparent => new(0x00FFFFFF);

        private static readonly Dictionary<string, uint> ByName = BuildByName();
        private static readonly Dictionary<uint, string> PrintedName = BuildPrintedNames();

        private static Dictionary<string, uint> BuildByName()
        {
            var d = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, argb, _) in KnownColors.All) d[name] = argb;
            return d;
        }

        private static Dictionary<uint, string> BuildPrintedNames()
        {
            var d = new Dictionary<uint, string>();
            foreach (var (name, argb, printed) in KnownColors.All)
                if (printed) d[argb] = name;
            return d;
        }

        public static ArgbColor Parse(string s)
        {
            if (!TryParse(s, out var c)) throw new FormatException($"Invalid colour: '{s}'");
            return c;
        }

        public static bool TryParse(string? s, out ArgbColor color)
        {
            color = default;
            if (string.IsNullOrEmpty(s)) return false;

            if (s[0] == '#')
            {
                var hex = s.AsSpan(1);
                if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
                switch (hex.Length)
                {
                    case 3: // rgb
                        v = 0xFF000000 | Expand(v >> 8 & 0xF) << 16 | Expand(v >> 4 & 0xF) << 8 | Expand(v & 0xF);
                        break;
                    case 4: // argb
                        v = Expand(v >> 12 & 0xF) << 24 | Expand(v >> 8 & 0xF) << 16 | Expand(v >> 4 & 0xF) << 8 | Expand(v & 0xF);
                        break;
                    case 6: // rrggbb
                        v |= 0xFF000000;
                        break;
                    case 8: // aarrggbb
                        break;
                    default:
                        return false;
                }
                color = new ArgbColor(v);
                return true;
            }

            if (ByName.TryGetValue(s, out var named))
            {
                color = new ArgbColor(named);
                return true;
            }

            return false;
        }

        private static uint Expand(uint nibble) => nibble << 4 | nibble;

        /// <summary>The known colour name for the value, else <c>#aarrggbb</c> in lower case (what Avalonia printed).</summary>
        public override string ToString() =>
            PrintedName.TryGetValue(_argb, out var name) ? name : "#" + _argb.ToString("x8", CultureInfo.InvariantCulture);

        public bool Equals(ArgbColor other) => _argb == other._argb;
        public override bool Equals(object? obj) => obj is ArgbColor c && c._argb == _argb;
        public override int GetHashCode() => _argb.GetHashCode();
        public static bool operator ==(ArgbColor a, ArgbColor b) => a._argb == b._argb;
        public static bool operator !=(ArgbColor a, ArgbColor b) => a._argb != b._argb;
    }
}
