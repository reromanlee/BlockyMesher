namespace reromanlee.BlockyMesher.Meshing
{
    /// <summary>
    /// Burst-blittable 64-entry flood-fill lookup packed into eight ulong words (zero managed references).
    /// Determines which of the 6 corner-adjacent blocks connect to the front block through light-passing blocks.
    /// Bit order: front+U (0), front+V (1), own+U (2), own+V (3), front+U+V (4), own+U+V (5).
    /// </summary>
    internal struct LightConnectionTable
    {
        private ulong _word0;
        private ulong _word1;
        private ulong _word2;
        private ulong _word3;
        private ulong _word4;
        private ulong _word5;
        private ulong _word6;
        private ulong _word7;

        public byte this[int passableMask]
        {
            get
            {
                ulong word = (passableMask >> 3) switch
                {
                    0 => _word0,
                    1 => _word1,
                    2 => _word2,
                    3 => _word3,
                    4 => _word4,
                    5 => _word5,
                    6 => _word6,
                    _ => _word7,
                };
                return (byte)(word >> ((passableMask & 7) << 3));
            }
        }

        public static LightConnectionTable Create()
        {
            return new LightConnectionTable
            {
                _word0 = Pack8(0, 1, 2, 3, 0, 5, 2, 7),
                _word1 = Pack8(0, 1, 10, 11, 0, 5, 10, 15),
                _word2 = Pack8(0, 17, 18, 19, 0, 21, 18, 23),
                _word3 = Pack8(0, 17, 26, 27, 0, 21, 26, 31),
                _word4 = Pack8(0, 1, 2, 3, 0, 37, 2, 39),
                _word5 = Pack8(0, 1, 42, 43, 0, 45, 46, 47),
                _word6 = Pack8(0, 49, 50, 51, 0, 53, 54, 55),
                _word7 = Pack8(0, 57, 58, 59, 0, 61, 62, 63),
            };
        }

        private static ulong Pack8(byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7)
        {
            return (ulong)b0
                | ((ulong)b1 << 8)
                | ((ulong)b2 << 16)
                | ((ulong)b3 << 24)
                | ((ulong)b4 << 32)
                | ((ulong)b5 << 40)
                | ((ulong)b6 << 48)
                | ((ulong)b7 << 56);
        }
    }
}
