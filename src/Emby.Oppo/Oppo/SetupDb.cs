using System;
using System.Collections.Generic;
using System.Text;

namespace Emby.Oppo.Oppo
{
    /// <summary>
    /// Read-only reader of the small SQLite file the OPPO builds for its phone app (/getsetupmenu, then
    /// /getsetupdbfile: tables setupInfo, setupOSD, extraInfo). Only what that file needs: table B-trees
    /// (interior and leaf pages), overflow pages, the record format, UTF-8 text. No index, no WAL, no
    /// write. Emby has no SQLite library that a plugin can rely on, so this avoids a third DLL.
    /// </summary>
    internal sealed class SetupDb
    {
        private readonly byte[] _data;
        private readonly int _pageSize;
        private readonly int _usable;

        private SetupDb(byte[] data)
        {
            _data = data;
            int ps = (data[16] << 8) | data[17];
            _pageSize = ps == 1 ? 65536 : ps;
            _usable = _pageSize - data[20];
        }

        /// <summary>Opens a database file's bytes, or null if they are not an SQLite 3 file.</summary>
        public static SetupDb Open(byte[] data)
        {
            if (data == null || data.Length < 100) return null;
            if (Encoding.ASCII.GetString(data, 0, 16) != "SQLite format 3\0") return null;
            int ps = (data[16] << 8) | data[17];
            if (ps != 1 && (ps < 512 || (ps & (ps - 1)) != 0)) return null;
            var db = new SetupDb(data);
            return data.Length >= db._pageSize ? db : null;
        }

        /// <summary>
        /// Every row of a table, as values (long, double, string, byte[] or null) in column order. An
        /// INTEGER PRIMARY KEY column would read as null (its value is the rowid): the OPPO's tables have none.
        /// </summary>
        public List<object[]> Rows(string table)
        {
            int root = 0;
            foreach (var row in Scan(1))
                if (row.Length >= 4 && Equals(row[0], "table") && string.Equals(row[1] as string, table, StringComparison.OrdinalIgnoreCase))
                    root = Convert.ToInt32(row[3]);
            var result = new List<object[]>();
            if (root > 0) result.AddRange(Scan(root));
            return result;
        }

        private IEnumerable<object[]> Scan(int page)
        {
            var stack = new Stack<int>();
            stack.Push(page);
            int guard = 0;
            while (stack.Count > 0)
            {
                if (++guard > 100000) throw new FormatException("SQLite page loop");
                int pg = stack.Pop();
                int start = (pg - 1) * _pageSize;
                if (pg < 1 || start + _pageSize > _data.Length) throw new FormatException("SQLite page out of range");
                int h = pg == 1 ? start + 100 : start;
                byte type = _data[h];
                int cells = U16(h + 3);
                if (type == 0x05)
                {
                    // Interior table page: children right to left on the stack, so rows come out in order.
                    stack.Push((int)U32(h + 8));
                    for (int i = cells - 1; i >= 0; i--) stack.Push((int)U32(start + U16(h + 12 + 2 * i)));
                }
                else if (type == 0x0D)
                {
                    for (int i = 0; i < cells; i++) yield return Cell(start + U16(h + 8 + 2 * i));
                }
                else throw new FormatException("SQLite page type " + type);
            }
        }

        private object[] Cell(int p)
        {
            long payload = Varint(ref p);
            Varint(ref p);   // rowid
            return Record(Payload(p, payload));
        }

        /// <summary>The cell's payload, gathered from its overflow pages when it does not fit in the page.</summary>
        private byte[] Payload(int p, long size)
        {
            int x = _usable - 35;
            if (size <= x) return Slice(p, (int)size);
            int m = (_usable - 12) * 32 / 255 - 23;
            int k = (int)(m + (size - m) % (_usable - 4));
            int local = k <= x ? k : m;
            var buffer = new byte[size];
            Buffer.BlockCopy(_data, p, buffer, 0, local);
            int done = local;
            int next = (int)U32(p + local);
            while (done < size && next > 0)
            {
                int start = (next - 1) * _pageSize;
                if (start + _pageSize > _data.Length) throw new FormatException("SQLite overflow out of range");
                int n = (int)Math.Min(_usable - 4, size - done);
                Buffer.BlockCopy(_data, start + 4, buffer, done, n);
                done += n;
                next = (int)U32(start);
            }
            return buffer;
        }

        private static object[] Record(byte[] r)
        {
            int p = 0;
            long headerSize = Varint(r, ref p);
            var types = new List<long>();
            while (p < headerSize) types.Add(Varint(r, ref p));
            p = (int)headerSize;
            var values = new object[types.Count];
            for (int i = 0; i < types.Count; i++)
            {
                long t = types[i];
                switch (t)
                {
                    case 0: values[i] = null; break;
                    case 1: values[i] = (long)(sbyte)r[p]; p += 1; break;
                    case 2: values[i] = (long)(short)((r[p] << 8) | r[p + 1]); p += 2; break;
                    case 3: values[i] = BigEndian(r, p, 3, true); p += 3; break;
                    case 4: values[i] = BigEndian(r, p, 4, true); p += 4; break;
                    case 5: values[i] = BigEndian(r, p, 6, true); p += 6; break;
                    case 6: values[i] = BigEndian(r, p, 8, true); p += 8; break;
                    case 7: values[i] = BitConverter.Int64BitsToDouble(BigEndian(r, p, 8, false)); p += 8; break;
                    case 8: values[i] = 0L; break;
                    case 9: values[i] = 1L; break;
                    default:
                        if (t >= 12)
                        {
                            int len = (int)((t - (t % 2 == 0 ? 12 : 13)) / 2);
                            if (t % 2 == 0) { var b = new byte[len]; Buffer.BlockCopy(r, p, b, 0, len); values[i] = b; }
                            else values[i] = Encoding.UTF8.GetString(r, p, len);
                            p += len;
                        }
                        break;
                }
            }
            return values;
        }

        private static long BigEndian(byte[] r, int p, int n, bool signed)
        {
            long v = 0;
            for (int i = 0; i < n; i++) v = (v << 8) | r[p + i];
            if (signed && n < 8 && (r[p] & 0x80) != 0) v -= 1L << (8 * n);
            return v;
        }

        private byte[] Slice(int p, int n)
        {
            var b = new byte[n];
            Buffer.BlockCopy(_data, p, b, 0, n);
            return b;
        }

        private int U16(int p) => (_data[p] << 8) | _data[p + 1];
        private uint U32(int p) => (uint)((_data[p] << 24) | (_data[p + 1] << 16) | (_data[p + 2] << 8) | _data[p + 3]);
        private long Varint(ref int p) => Varint(_data, ref p);

        private static long Varint(byte[] d, ref int p)
        {
            long v = 0;
            for (int i = 0; i < 8; i++)
            {
                byte b = d[p++];
                v = (v << 7) | (uint)(b & 0x7f);
                if ((b & 0x80) == 0) return v;
            }
            return (v << 8) | d[p++];
        }
    }
}
