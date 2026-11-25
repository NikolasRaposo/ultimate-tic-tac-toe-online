using System;

namespace UTTT.Core {

    /// <summary>
    /// Everything a client needs to draw the match, sent by the host after every change and
    /// to a player who (re)connects. One snapshot replaces any per-move deltas, so a client that
    /// missed messages is always one packet away from the correct state.
    /// Layout: [version][board 85 bytes][session fields]. ~100 bytes total.
    /// </summary>
    public struct MatchSnapshot {

        public const byte FormatVersion = 1;
        private const int HeaderSize = 1;
        private const int SessionSize = 14; // 3 enums + 4 ushorts + flags + seat + countdown
        public const int Size = HeaderSize + UltimateBoard.SerializedSize + SessionSize;

        public MatchPhase Phase;
        public EndReason EndReason;
        public Mark LastWinner;
        public int XWins;
        public int OWins;
        public int Draws;
        public int GameNumber;
        public bool SeatConnected0;
        public bool SeatConnected1;
        public bool SeatTaken1;
        public bool Rematch0;
        public bool Rematch1;
        public int DisconnectedSeat;
        public float ReconnectSecondsLeft;

        public byte[] Serialize(UltimateBoard board) {
            var buffer = new byte[Size];
            buffer[0] = FormatVersion;
            board.WriteTo(buffer, HeaderSize);

            int o = HeaderSize + UltimateBoard.SerializedSize;
            buffer[o++] = (byte)Phase;
            buffer[o++] = (byte)EndReason;
            buffer[o++] = (byte)LastWinner;
            WriteUShort(buffer, ref o, XWins);
            WriteUShort(buffer, ref o, OWins);
            WriteUShort(buffer, ref o, Draws);
            WriteUShort(buffer, ref o, GameNumber);
            byte flags = 0;
            if (SeatConnected0) flags |= 1;
            if (SeatConnected1) flags |= 2;
            if (SeatTaken1) flags |= 4;
            if (Rematch0) flags |= 8;
            if (Rematch1) flags |= 16;
            buffer[o++] = flags;
            buffer[o++] = (byte)(DisconnectedSeat + 1);
            // Whole seconds are enough for a countdown label.
            buffer[o] = (byte)Math.Min(255, (int)Math.Ceiling(ReconnectSecondsLeft));
            return buffer;
        }

        /// <summary>Parses a snapshot into <paramref name="board"/>. Throws <see cref="FormatException"/> on bad data.</summary>
        public static MatchSnapshot Deserialize(byte[] buffer, UltimateBoard board) {
            if (buffer == null || buffer.Length != Size) throw new FormatException("Unexpected snapshot size");
            if (buffer[0] != FormatVersion) throw new FormatException("Unknown snapshot version " + buffer[0]);
            board.ReadFrom(buffer, HeaderSize);

            int o = HeaderSize + UltimateBoard.SerializedSize;
            var s = new MatchSnapshot {
                Phase = (MatchPhase)buffer[o++],
                EndReason = (EndReason)buffer[o++],
                LastWinner = (Mark)buffer[o++],
                XWins = ReadUShort(buffer, ref o),
                OWins = ReadUShort(buffer, ref o),
                Draws = ReadUShort(buffer, ref o),
                GameNumber = ReadUShort(buffer, ref o),
            };
            byte flags = buffer[o++];
            s.SeatConnected0 = (flags & 1) != 0;
            s.SeatConnected1 = (flags & 2) != 0;
            s.SeatTaken1 = (flags & 4) != 0;
            s.Rematch0 = (flags & 8) != 0;
            s.Rematch1 = (flags & 16) != 0;
            s.DisconnectedSeat = buffer[o++] - 1;
            s.ReconnectSecondsLeft = buffer[o];
            if ((byte)s.Phase > (byte)MatchPhase.GameOver) throw new FormatException("Invalid phase");
            return s;
        }

        private static void WriteUShort(byte[] b, ref int o, int value) {
            value = Math.Max(0, Math.Min(ushort.MaxValue, value));
            b[o++] = (byte)(value & 0xFF);
            b[o++] = (byte)(value >> 8);
        }

        private static int ReadUShort(byte[] b, ref int o) {
            int value = b[o] | (b[o + 1] << 8);
            o += 2;
            return value;
        }
    }
}
