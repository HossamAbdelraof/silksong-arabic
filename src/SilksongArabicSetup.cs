// Native zero-dependency Windows Setup for Hollow Knight: Silksong Arabic Patch.
// Targets .NET Framework 4.x (built into every Windows 10 / 11 machine).
// No Python, no numpy, no PyInstaller, no external DLLs.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Xml;

namespace SilksongArabicSetup
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--cli-test")
            {
                try
                {
                    Patcher.RunCliTest(args[1]);
                    Environment.ExitCode = 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("CLI TEST FAILED: " + ex);
                    Environment.ExitCode = 1;
                }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var form = new SetupForm();
            if (args.Length >= 2 && args[0] == "--screenshot")
            {
                string outPath = args[1];
                form.Shown += delegate
                {
                    form.Refresh();
                    Application.DoEvents();
                    using (var bmp = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                        bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    form.Close();
                };
            }
            Application.Run(form);
        }
    }

    // ---------- Minimal flat JSON object parser ({ "k": "v", ... }) ----------
    static class SimpleJson
    {
        public static Dictionary<string, string> ParseFlatObject(string json)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            int i = 0;
            int n = json.Length;
            SkipWs(json, ref i, n);
            if (i < n && json[i] == '\uFEFF') { i++; SkipWs(json, ref i, n); }
            if (i >= n || json[i] != '{') throw new FormatException("Expected '{' in JSON.");
            i++;
            while (true)
            {
                SkipWs(json, ref i, n);
                if (i < n && json[i] == '}') break;
                string key = ReadString(json, ref i, n);
                SkipWs(json, ref i, n);
                if (i >= n || json[i] != ':') throw new FormatException("Expected ':' in JSON.");
                i++;
                SkipWs(json, ref i, n);
                string val = ReadString(json, ref i, n);
                result[key] = val;
                SkipWs(json, ref i, n);
                if (i < n && json[i] == ',') { i++; continue; }
                if (i < n && json[i] == '}') break;
                throw new FormatException("Expected ',' or '}' in JSON at pos " + i);
            }
            return result;
        }

        private static void SkipWs(string s, ref int i, int n)
        {
            while (i < n && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static string ReadString(string s, ref int i, int n)
        {
            if (i >= n || s[i] != '"') throw new FormatException("Expected '\"' in JSON at pos " + i);
            i++;
            var sb = new StringBuilder();
            while (i < n)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (i >= n) throw new FormatException("Unterminated escape in JSON.");
                    char e = s[i++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > n) throw new FormatException("Invalid \\u escape.");
                            int code = Convert.ToInt32(s.Substring(i, 4), 16);
                            sb.Append((char)code);
                            i += 4;
                            break;
                        default:
                            sb.Append(e);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new FormatException("Unterminated string in JSON.");
        }
    }

    // ---------- Arabic Presentation Forms-B shaper & tag-aware RTL wrapper ----------
    static class ArabicShaper
    {
        private static readonly Dictionary<int, int[]> Forms = new Dictionary<int, int[]>
        {
            { 0x0621, new[] { 0xFE80, -1, -1, -1 } },
            { 0x0622, new[] { 0xFE81, 0xFE82, -1, -1 } },
            { 0x0623, new[] { 0xFE83, 0xFE84, -1, -1 } },
            { 0x0624, new[] { 0xFE85, 0xFE86, -1, -1 } },
            { 0x0625, new[] { 0xFE87, 0xFE88, -1, -1 } },
            { 0x0626, new[] { 0xFE89, 0xFE8A, 0xFE8B, 0xFE8C } },
            { 0x0627, new[] { 0xFE8D, 0xFE8E, -1, -1 } },
            { 0x0628, new[] { 0xFE8F, 0xFE90, 0xFE91, 0xFE92 } },
            { 0x0629, new[] { 0xFE93, 0xFE94, -1, -1 } },
            { 0x062A, new[] { 0xFE95, 0xFE96, 0xFE97, 0xFE98 } },
            { 0x062B, new[] { 0xFE99, 0xFE9A, 0xFE9B, 0xFE9C } },
            { 0x062C, new[] { 0xFE9D, 0xFE9E, 0xFE9F, 0xFEA0 } },
            { 0x062D, new[] { 0xFEA1, 0xFEA2, 0xFEA3, 0xFEA4 } },
            { 0x062E, new[] { 0xFEA5, 0xFEA6, 0xFEA7, 0xFEA8 } },
            { 0x062F, new[] { 0xFEA9, 0xFEAA, -1, -1 } },
            { 0x0630, new[] { 0xFEAB, 0xFEAC, -1, -1 } },
            { 0x0631, new[] { 0xFEAD, 0xFEAE, -1, -1 } },
            { 0x0632, new[] { 0xFEAF, 0xFEB0, -1, -1 } },
            { 0x0633, new[] { 0xFEB1, 0xFEB2, 0xFEB3, 0xFEB4 } },
            { 0x0634, new[] { 0xFEB5, 0xFEB6, 0xFEB7, 0xFEB8 } },
            { 0x0635, new[] { 0xFEB9, 0xFEBA, 0xFEBB, 0xFEBC } },
            { 0x0636, new[] { 0xFEBD, 0xFEBE, 0xFEBF, 0xFEC0 } },
            { 0x0637, new[] { 0xFEC1, 0xFEC2, 0xFEC3, 0xFEC4 } },
            { 0x0638, new[] { 0xFEC5, 0xFEC6, 0xFEC7, 0xFEC8 } },
            { 0x0639, new[] { 0xFEC9, 0xFECA, 0xFECB, 0xFECC } },
            { 0x063A, new[] { 0xFECD, 0xFECE, 0xFECF, 0xFED0 } },
            { 0x0640, new[] { 0x0640, 0x0640, 0x0640, 0x0640 } },
            { 0x0641, new[] { 0xFED1, 0xFED2, 0xFED3, 0xFED4 } },
            { 0x0642, new[] { 0xFED5, 0xFED6, 0xFED7, 0xFED8 } },
            { 0x0643, new[] { 0xFED9, 0xFEDA, 0xFEDB, 0xFEDC } },
            { 0x0644, new[] { 0xFEDD, 0xFEDE, 0xFEDF, 0xFEE0 } },
            { 0x0645, new[] { 0xFEE1, 0xFEE2, 0xFEE3, 0xFEE4 } },
            { 0x0646, new[] { 0xFEE5, 0xFEE6, 0xFEE7, 0xFEE8 } },
            { 0x0647, new[] { 0xFEE9, 0xFEEA, 0xFEEB, 0xFEEC } },
            { 0x0648, new[] { 0xFEED, 0xFEEE, -1, -1 } },
            { 0x0649, new[] { 0xFEEF, 0xFEF0, -1, -1 } },
            { 0x064A, new[] { 0xFEF1, 0xFEF2, 0xFEF3, 0xFEF4 } },
        };

        private static readonly Dictionary<int, int[]> LamAlef = new Dictionary<int, int[]>
        {
            { 0x0622, new[] { 0xFEF5, 0xFEF6 } },
            { 0x0623, new[] { 0xFEF7, 0xFEF8 } },
            { 0x0625, new[] { 0xFEF9, 0xFEFA } },
            { 0x0627, new[] { 0xFEFB, 0xFEFC } },
        };

        private static readonly Regex TagSplitRe = new Regex(@"(<(?:h?page(?:=[^>]*)?|br)>|\n)", RegexOptions.Compiled);
        private static readonly Regex HasArabicRe = new Regex(@"[\u0600-\u06FF]", RegexOptions.Compiled);
        public static readonly Regex HasArabicAnyRe = new Regex(@"[\u0600-\u06FF\uFE70-\uFEFC]", RegexOptions.Compiled);
        private static readonly Regex LtrRunRe = new Regex(
            @"(\{\d+\}|[A-Za-z0-9][A-Za-z0-9'\u2019._:/-]*(?:\s+[A-Za-z0-9][A-Za-z0-9'\u2019._:/-]*)*)",
            RegexOptions.Compiled);

        private static bool IsTashkeel(int cp)
        {
            return (cp >= 0x064B && cp <= 0x065F) || cp == 0x0670;
        }

        private static char MirrorChar(char c)
        {
            switch (c)
            {
                case '(': return ')';
                case ')': return '(';
                case '[': return ']';
                case ']': return '[';
                case '\u00AB': return '\u00BB';
                case '\u00BB': return '\u00AB';
                default: return c;
            }
        }

        private static bool JoinsPrev(int cp)
        {
            int[] f;
            return Forms.TryGetValue(cp, out f) && f[1] != -1;
        }

        private static bool JoinsNext(int cp)
        {
            int[] f;
            return Forms.TryGetValue(cp, out f) && f[2] != -1;
        }

        public static string ShapeArabic(string text)
        {
            var clean = new StringBuilder(text.Length);
            for (int k = 0; k < text.Length; k++)
            {
                if (!IsTashkeel(text[k])) clean.Append(text[k]);
            }

            var tCp = new List<int>(clean.Length);
            var tAlef = new List<int>(clean.Length);
            int i = 0;
            int n = clean.Length;
            while (i < n)
            {
                int cp = clean[i];
                if (cp == 0x0644 && i + 1 < n && LamAlef.ContainsKey(clean[i + 1]))
                {
                    tCp.Add(cp);
                    tAlef.Add(clean[i + 1]);
                    i += 2;
                }
                else
                {
                    tCp.Add(cp);
                    tAlef.Add(-1);
                    i++;
                }
            }

            var sb = new StringBuilder(tCp.Count);
            int m = tCp.Count;
            for (int idx = 0; idx < m; idx++)
            {
                bool prevConnects = idx > 0 && tAlef[idx - 1] == -1 && JoinsNext(tCp[idx - 1]);
                if (tAlef[idx] != -1)
                {
                    int[] lig = LamAlef[tAlef[idx]];
                    sb.Append((char)(prevConnects ? lig[1] : lig[0]));
                    continue;
                }

                int[] f;
                if (!Forms.TryGetValue(tCp[idx], out f))
                {
                    sb.Append((char)tCp[idx]);
                    continue;
                }

                bool nextConnects = idx + 1 < m && JoinsPrev(tCp[idx + 1]);
                if (prevConnects && nextConnects && f[3] != -1)
                    sb.Append((char)f[3]);
                else if (prevConnects && f[1] != -1)
                    sb.Append((char)f[1]);
                else if (nextConnects && f[2] != -1)
                    sb.Append((char)f[2]);
                else
                    sb.Append((char)f[0]);
            }
            return sb.ToString();
        }

        private static string ReverseLineRtl(string line)
        {
            if (!HasArabicRe.IsMatch(line)) return line;
            string shaped = ShapeArabic(line);
            var units = new List<string>(shaped.Length);
            int pos = 0;
            foreach (Match m in LtrRunRe.Matches(shaped))
            {
                for (int j = pos; j < m.Index; j++)
                    units.Add(MirrorChar(shaped[j]).ToString());
                units.Add(m.Value);
                pos = m.Index + m.Length;
            }
            for (int j = pos; j < shaped.Length; j++)
                units.Add(MirrorChar(shaped[j]).ToString());

            units.Reverse();
            var sb = new StringBuilder(shaped.Length);
            for (int j = 0; j < units.Count; j++) sb.Append(units[j]);
            return sb.ToString();
        }

        private static List<string> WrapLogicalWords(string segment, int maxChars)
        {
            string[] words = segment.Trim().Split(' ');
            var lines = new List<string>();
            var cur = new List<string>();
            int curLen = 0;
            foreach (string word in words)
            {
                if (word.Length == 0) continue;
                int addLen = cur.Count == 0 ? word.Length : word.Length + 1;
                if (cur.Count > 0 && curLen + addLen > maxChars)
                {
                    lines.Add(string.Join(" ", cur.ToArray()));
                    cur.Clear();
                    cur.Add(word);
                    curLen = word.Length;
                }
                else
                {
                    cur.Add(word);
                    curLen += addLen;
                }
            }
            if (cur.Count > 0) lines.Add(string.Join(" ", cur.ToArray()));
            if (lines.Count == 0) lines.Add("");
            return lines;
        }

        public static string ProcessSilksongText(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || !HasArabicRe.IsMatch(text)) return text;
            string[] parts = TagSplitRe.Split(text);
            var outParts = new StringBuilder(text.Length + 32);
            foreach (string part in parts)
            {
                if (string.IsNullOrEmpty(part)) continue;
                if (TagSplitRe.IsMatch(part) && TagSplitRe.Match(part).Length == part.Length)
                {
                    outParts.Append(part);
                    continue;
                }
                List<string> wrapped = WrapLogicalWords(part, maxChars);
                for (int i = 0; i < wrapped.Count; i++)
                {
                    if (i > 0) outParts.Append("<br>");
                    outParts.Append(ReverseLineRtl(wrapped[i]));
                }
            }
            return outParts.ToString();
        }
    }

    // ---------- Unity Binary IO (AES, TextAsset, SerializedFile v22, UnityFS v8) ----------
    static class UnityCrypto
    {
        private static readonly byte[] KeyBytes = Encoding.ASCII.GetBytes("UKu52ePUBwetZ9wNX88o54dnfKRu0T1l");

        public static string DecryptSheetB64(string b64)
        {
            byte[] cipher = Convert.FromBase64String(b64);
            using (Aes aes = Aes.Create())
            {
                aes.Key = KeyBytes;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.PKCS7;
                using (ICryptoTransform dec = aes.CreateDecryptor())
                {
                    byte[] plain = dec.TransformFinalBlock(cipher, 0, cipher.Length);
                    return Encoding.UTF8.GetString(plain);
                }
            }
        }

        public static string EncryptSheetB64(string xmlText)
        {
            byte[] plain = Encoding.UTF8.GetBytes(xmlText);
            using (Aes aes = Aes.Create())
            {
                aes.Key = KeyBytes;
                aes.Mode = CipherMode.ECB;
                aes.Padding = PaddingMode.PKCS7;
                using (ICryptoTransform enc = aes.CreateEncryptor())
                {
                    byte[] cipher = enc.TransformFinalBlock(plain, 0, plain.Length);
                    return Convert.ToBase64String(cipher);
                }
            }
        }

        public static void ParseTextAsset(byte[] obj, out string name, out string script)
        {
            int nlen = BitConverter.ToInt32(obj, 0);
            name = Encoding.UTF8.GetString(obj, 4, nlen);
            int p = 4 + ((nlen + 3) & ~3);
            int slen = BitConverter.ToInt32(obj, p);
            script = Encoding.UTF8.GetString(obj, p + 4, slen);
        }

        public static byte[] BuildTextAsset(string name, string script)
        {
            byte[] nb = Encoding.UTF8.GetBytes(name);
            byte[] sb = Encoding.UTF8.GetBytes(script);
            int npad = (4 - (nb.Length % 4)) % 4;
            int spad = (4 - (sb.Length % 4)) % 4;
            byte[] buf = new byte[4 + nb.Length + npad + 4 + sb.Length + spad];
            int p = 0;
            Buffer.BlockCopy(BitConverter.GetBytes(nb.Length), 0, buf, p, 4); p += 4;
            Buffer.BlockCopy(nb, 0, buf, p, nb.Length); p += nb.Length + npad;
            Buffer.BlockCopy(BitConverter.GetBytes(sb.Length), 0, buf, p, 4); p += 4;
            Buffer.BlockCopy(sb, 0, buf, p, sb.Length);
            return buf;
        }
    }

    sealed class SerializedObjectEntry
    {
        public long PathId;
        public ulong ByteStart;
        public uint ByteSize;
        public int TypeId;
        public int ClassId;
        public byte[] RawData;
    }

    sealed class SerializedFileV22
    {
        private readonly byte[] _raw;
        private readonly uint _metaSize;
        private readonly ulong _dataOffset;
        private readonly ulong _unknown;
        private readonly int _objTableOffset;
        private readonly byte[] _trailingMeta;
        public readonly List<SerializedObjectEntry> Objects = new List<SerializedObjectEntry>();

        private static uint ReadUInt32BE(byte[] b, int o)
        {
            return ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        }

        private static ulong ReadUInt64BE(byte[] b, int o)
        {
            return ((ulong)ReadUInt32BE(b, o) << 32) | ReadUInt32BE(b, o + 4);
        }

        private static void WriteUInt32BE(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24);
            b[o + 1] = (byte)(v >> 16);
            b[o + 2] = (byte)(v >> 8);
            b[o + 3] = (byte)v;
        }

        private static void WriteUInt64BE(byte[] b, int o, ulong v)
        {
            WriteUInt32BE(b, o, (uint)(v >> 32));
            WriteUInt32BE(b, o + 4, (uint)(v & 0xFFFFFFFFUL));
        }

        public SerializedFileV22(byte[] data)
        {
            _raw = data;
            uint ver = ReadUInt32BE(data, 8);
            if (ver < 22) throw new NotSupportedException("Expected SerializedFile v22+, got " + ver);
            if (data[16] != 0) throw new NotSupportedException("Only little-endian Unity assets are supported.");

            _metaSize = ReadUInt32BE(data, 20);
            _dataOffset = ReadUInt64BE(data, 32);
            _unknown = ReadUInt64BE(data, 40);

            int off = 48;
            while (data[off] != 0) off++;
            off++; // skip null
            off += 4; // targetPlatform
            byte enableTT = data[off++];
            int typeCount = BitConverter.ToInt32(data, off); off += 4;

            var classIds = new int[typeCount];
            for (int i = 0; i < typeCount; i++)
            {
                int cid = BitConverter.ToInt32(data, off); off += 4;
                off += 1; // isStrippedType
                off += 2; // scriptTypeIndex
                off += (cid == 114) ? 32 : 16;
                if (enableTT != 0)
                {
                    uint nc = BitConverter.ToUInt32(data, off); off += 4;
                    uint sbs = BitConverter.ToUInt32(data, off); off += 4;
                    off += (int)(nc * 32 + sbs);
                    uint dc = BitConverter.ToUInt32(data, off); off += 4;
                    off += (int)(dc * 4);
                }
                classIds[i] = cid;
            }

            int objCount = BitConverter.ToInt32(data, off); off += 4;
            _objTableOffset = off;
            for (int i = 0; i < objCount; i++)
            {
                off = (off + 3) & ~3;
                long pid = BitConverter.ToInt64(data, off); off += 8;
                ulong bs = BitConverter.ToUInt64(data, off); off += 8;
                uint sz = BitConverter.ToUInt32(data, off); off += 4;
                int tid = BitConverter.ToInt32(data, off); off += 4;
                byte[] objData = new byte[sz];
                Buffer.BlockCopy(data, (int)(_dataOffset + bs), objData, 0, (int)sz);
                Objects.Add(new SerializedObjectEntry
                {
                    PathId = pid,
                    ByteStart = bs,
                    ByteSize = sz,
                    TypeId = tid,
                    ClassId = classIds[tid],
                    RawData = objData
                });
            }
            int trailLen = (int)_dataOffset - off;
            _trailingMeta = new byte[trailLen];
            Buffer.BlockCopy(data, off, _trailingMeta, 0, trailLen);
        }

        public byte[] Rebuild(Dictionary<long, byte[]> replacements)
        {
            using (var tableStream = new MemoryStream())
            using (var dataStream = new MemoryStream())
            {
                foreach (var obj in Objects)
                {
                    byte[] payload;
                    if (!replacements.TryGetValue(obj.PathId, out payload))
                        payload = obj.RawData;

                    int pad = (int)((8 - (dataStream.Length % 8)) % 8);
                    for (int p = 0; p < pad; p++) dataStream.WriteByte(0);

                    ulong newStart = (ulong)dataStream.Length;
                    uint newSize = (uint)payload.Length;
                    dataStream.Write(payload, 0, payload.Length);

                    int tpad = (4 - ((_objTableOffset + (int)tableStream.Length) % 4)) % 4;
                    for (int p = 0; p < tpad; p++) tableStream.WriteByte(0);

                    tableStream.Write(BitConverter.GetBytes(obj.PathId), 0, 8);
                    tableStream.Write(BitConverter.GetBytes(newStart), 0, 8);
                    tableStream.Write(BitConverter.GetBytes(newSize), 0, 4);
                    tableStream.Write(BitConverter.GetBytes(obj.TypeId), 0, 4);
                }

                byte[] objTable = tableStream.ToArray();
                byte[] dataBlob = dataStream.ToArray();

                int prefixLen = _objTableOffset - 48;
                if (48 + prefixLen + objTable.Length + _trailingMeta.Length != (int)_dataOffset)
                    throw new InvalidOperationException("SerializedFile metadata offset mismatch.");

                byte[] result = new byte[(int)_dataOffset + dataBlob.Length];
                Buffer.BlockCopy(_raw, 0, result, 0, 48);
                WriteUInt32BE(result, 20, _metaSize);
                WriteUInt64BE(result, 24, (ulong)result.Length);
                WriteUInt64BE(result, 32, _dataOffset);
                WriteUInt64BE(result, 40, _unknown);
                Buffer.BlockCopy(_raw, 48, result, 48, prefixLen);
                Buffer.BlockCopy(objTable, 0, result, _objTableOffset, objTable.Length);
                Buffer.BlockCopy(_trailingMeta, 0, result, _objTableOffset + objTable.Length, _trailingMeta.Length);
                Buffer.BlockCopy(dataBlob, 0, result, (int)_dataOffset, dataBlob.Length);
                return result;
            }
        }
    }

    sealed class UnityFSBundle
    {
        public string Signature;
        public uint FormatVersion;
        public string UnityVersion;
        public string UnityRevision;
        public byte[] UncompressedDataHash;
        public List<string> NodeNames = new List<string>();
        public List<uint> NodeFlags = new List<uint>();
        public List<byte[]> NodeBlobs = new List<byte[]>();

        private static uint ReadUInt32BE(byte[] b, int o)
        {
            return ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        }

        private static ushort ReadUInt16BE(byte[] b, int o)
        {
            return (ushort)((b[o] << 8) | b[o + 1]);
        }

        private static ulong ReadUInt64BE(byte[] b, int o)
        {
            return ((ulong)ReadUInt32BE(b, o) << 32) | ReadUInt32BE(b, o + 4);
        }

        private static void WriteUInt16BE(Stream s, ushort v)
        {
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)(v & 0xFF));
        }

        private static void WriteUInt32BE(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24));
            s.WriteByte((byte)(v >> 16));
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)(v & 0xFF));
        }

        private static void WriteUInt64BE(Stream s, ulong v)
        {
            WriteUInt32BE(s, (uint)(v >> 32));
            WriteUInt32BE(s, (uint)(v & 0xFFFFFFFFUL));
        }

        private static string ReadCStr(byte[] b, ref int pos)
        {
            int end = pos;
            while (b[end] != 0) end++;
            string s = Encoding.UTF8.GetString(b, pos, end - pos);
            pos = end + 1;
            return s;
        }

        private static byte[] Lz4Decompress(byte[] src, int srcOff, int srcLen, int uncompSize)
        {
            byte[] dst = new byte[uncompSize];
            int i = srcOff;
            int end = srcOff + srcLen;
            int d = 0;
            while (i < end)
            {
                int token = src[i++];
                int litLen = token >> 4;
                if (litLen == 15)
                {
                    int b;
                    do { b = src[i++]; litLen += b; } while (b == 255);
                }
                Buffer.BlockCopy(src, i, dst, d, litLen);
                i += litLen;
                d += litLen;
                if (i >= end) break;
                int offset = src[i] | (src[i + 1] << 8);
                i += 2;
                int matchLen = (token & 0x0F) + 4;
                if (matchLen == 19)
                {
                    int b;
                    do { b = src[i++]; matchLen += b; } while (b == 255);
                }
                int mp = d - offset;
                for (int k = 0; k < matchLen; k++)
                    dst[d++] = dst[mp++];
            }
            if (d != uncompSize) throw new InvalidDataException("LZ4 decompressed size mismatch: " + d + " != " + uncompSize);
            return dst;
        }

        public UnityFSBundle(byte[] data)
        {
            int pos = 0;
            Signature = ReadCStr(data, ref pos);
            if (Signature != "UnityFS") throw new InvalidDataException("Unexpected bundle signature: " + Signature);
            FormatVersion = ReadUInt32BE(data, pos); pos += 4;
            UnityVersion = ReadCStr(data, ref pos);
            UnityRevision = ReadCStr(data, ref pos);
            ReadUInt64BE(data, pos); pos += 8; // total size
            uint csize = ReadUInt32BE(data, pos); pos += 4;
            uint usize = ReadUInt32BE(data, pos); pos += 4;
            uint flags = ReadUInt32BE(data, pos); pos += 4;
            if (FormatVersion >= 7) pos = (pos + 15) & ~15;

            uint compType = flags & 0x3FU;
            int binfoOff;
            int blocksStart;
            if ((flags & 0x80U) != 0)
            {
                binfoOff = data.Length - (int)csize;
                blocksStart = pos;
            }
            else
            {
                binfoOff = pos;
                blocksStart = pos + (int)csize;
                if ((flags & 0x200U) != 0) blocksStart = (blocksStart + 15) & ~15;
            }

            byte[] binfo;
            if (compType == 0)
            {
                binfo = new byte[usize];
                Buffer.BlockCopy(data, binfoOff, binfo, 0, (int)usize);
            }
            else if (compType == 2 || compType == 3)
            {
                binfo = Lz4Decompress(data, binfoOff, (int)csize, (int)usize);
            }
            else
            {
                throw new NotSupportedException("Unsupported blocksInfo compression: " + compType);
            }

            int bp = 0;
            UncompressedDataHash = new byte[16];
            Buffer.BlockCopy(binfo, bp, UncompressedDataHash, 0, 16); bp += 16;
            uint numBlocks = ReadUInt32BE(binfo, bp); bp += 4;
            var bu = new uint[numBlocks];
            var bc = new uint[numBlocks];
            var bf = new ushort[numBlocks];
            for (int i = 0; i < numBlocks; i++)
            {
                bu[i] = ReadUInt32BE(binfo, bp); bp += 4;
                bc[i] = ReadUInt32BE(binfo, bp); bp += 4;
                bf[i] = ReadUInt16BE(binfo, bp); bp += 2;
            }

            uint numNodes = ReadUInt32BE(binfo, bp); bp += 4;
            var no = new ulong[numNodes];
            var ns = new ulong[numNodes];
            for (int i = 0; i < numNodes; i++)
            {
                no[i] = ReadUInt64BE(binfo, bp); bp += 8;
                ns[i] = ReadUInt64BE(binfo, bp); bp += 8;
                NodeFlags.Add(ReadUInt32BE(binfo, bp)); bp += 4;
                NodeNames.Add(ReadCStr(binfo, ref bp));
            }

            byte[] streamBuf;
            using (var ms = new MemoryStream())
            {
                int cur = blocksStart;
                for (int i = 0; i < numBlocks; i++)
                {
                    int ct = bf[i] & 0x3F;
                    if (ct == 0)
                    {
                        ms.Write(data, cur, (int)bc[i]);
                    }
                    else if (ct == 2 || ct == 3)
                    {
                        byte[] dec = Lz4Decompress(data, cur, (int)bc[i], (int)bu[i]);
                        ms.Write(dec, 0, dec.Length);
                    }
                    else
                    {
                        throw new NotSupportedException("Unsupported block compression: " + ct);
                    }
                    cur += (int)bc[i];
                }
                streamBuf = ms.ToArray();
            }

            for (int i = 0; i < numNodes; i++)
            {
                byte[] blob = new byte[ns[i]];
                Buffer.BlockCopy(streamBuf, (int)no[i], blob, 0, (int)ns[i]);
                NodeBlobs.Add(blob);
            }
        }

        public byte[] Write()
        {
            byte[] streamData;
            var dirOffsets = new ulong[NodeBlobs.Count];
            using (var ms = new MemoryStream())
            {
                for (int i = 0; i < NodeBlobs.Count; i++)
                {
                    if (i > 0)
                    {
                        int pad = (int)((16 - (ms.Length % 16)) % 16);
                        for (int p = 0; p < pad; p++) ms.WriteByte(0);
                    }
                    dirOffsets[i] = (ulong)ms.Length;
                    ms.Write(NodeBlobs[i], 0, NodeBlobs[i].Length);
                }
                streamData = ms.ToArray();
            }

            byte[] binfo;
            using (var bs = new MemoryStream())
            {
                bs.Write(UncompressedDataHash, 0, 16);
                WriteUInt32BE(bs, 1);
                WriteUInt32BE(bs, (uint)streamData.Length);
                WriteUInt32BE(bs, (uint)streamData.Length);
                WriteUInt16BE(bs, 0);
                WriteUInt32BE(bs, (uint)NodeBlobs.Count);
                for (int i = 0; i < NodeBlobs.Count; i++)
                {
                    WriteUInt64BE(bs, dirOffsets[i]);
                    WriteUInt64BE(bs, (ulong)NodeBlobs[i].Length);
                    WriteUInt32BE(bs, NodeFlags[i]);
                    byte[] nb = Encoding.UTF8.GetBytes(NodeNames[i]);
                    bs.Write(nb, 0, nb.Length);
                    bs.WriteByte(0);
                }
                binfo = bs.ToArray();
            }

            byte[] headerPre;
            using (var hs = new MemoryStream())
            {
                byte[] sig = Encoding.UTF8.GetBytes(Signature); hs.Write(sig, 0, sig.Length); hs.WriteByte(0);
                WriteUInt32BE(hs, FormatVersion);
                byte[] uv = Encoding.UTF8.GetBytes(UnityVersion); hs.Write(uv, 0, uv.Length); hs.WriteByte(0);
                byte[] ur = Encoding.UTF8.GetBytes(UnityRevision); hs.Write(ur, 0, ur.Length); hs.WriteByte(0);
                headerPre = hs.ToArray();
            }

            int preLen = headerPre.Length + 20;
            int align1 = (16 - (preLen % 16)) % 16;
            int afterBinfo = preLen + align1 + binfo.Length;
            int align2 = (16 - (afterBinfo % 16)) % 16;
            ulong totalSize = (ulong)(afterBinfo + align2 + streamData.Length);

            using (var outMs = new MemoryStream((int)totalSize))
            {
                outMs.Write(headerPre, 0, headerPre.Length);
                WriteUInt64BE(outMs, totalSize);
                WriteUInt32BE(outMs, (uint)binfo.Length);
                WriteUInt32BE(outMs, (uint)binfo.Length);
                WriteUInt32BE(outMs, 0x0240U);
                for (int p = 0; p < align1; p++) outMs.WriteByte(0);
                outMs.Write(binfo, 0, binfo.Length);
                for (int p = 0; p < align2; p++) outMs.WriteByte(0);
                outMs.Write(streamData, 0, streamData.Length);
                return outMs.ToArray();
            }
        }
    }

    // ---------- Patcher & Multi-Store Game Discovery ----------
    static class Patcher
    {
        private const long FallbackPidBody = 5794433375224441010L;
        private const long FallbackPidBodyFb = -251764186705980496L;
        private const long FallbackPidTitle = -483862280336074028L;
        private const long FallbackPidTitleFb = -432279378924626555L;

        private static readonly HashSet<string> NarrowSheets = new HashSet<string>(StringComparer.Ordinal)
        {
            "Quests", "Lore", "Inspect", "Journal"
        };

        private static readonly string[] ShopMarkers =
        {
            "SHOP", "_ITEM_", "MERCHANT", "FORGE_", "POUCH", "CHARM", "ARCHITECT_SHOP"
        };

        private static bool IsKeepEnglishKey(string key)
        {
            string ku = key.ToUpperInvariant();
            return ku.EndsWith("_NAME") || ku.EndsWith("_TITLE") || ku.EndsWith("_LOC")
                || ku.StartsWith("NAME_") || ku.StartsWith("INV_NAME_");
        }

        private static void GetWrapConfig(string sheet, string key, out int maxChars, out bool alignRight)
        {
            string ku = key.ToUpperInvariant();
            if (sheet == "Tools" || sheet == "UI")
            {
                maxChars = 24;
                alignRight = true;
                return;
            }
            if (ku.Contains("_DESC"))
            {
                for (int i = 0; i < ShopMarkers.Length; i++)
                {
                    if (ku.Contains(ShopMarkers[i]))
                    {
                        maxChars = 24;
                        alignRight = true;
                        return;
                    }
                }
            }
            if (NarrowSheets.Contains(sheet) || ku.Contains("_DESC") || ku.Contains("_WALL") || ku.Contains("_INV"))
            {
                maxChars = 30;
                alignRight = false;
                return;
            }
            maxChars = 38;
            alignRight = false;
        }

        public static string ResolveDataDir(string chosenPath)
        {
            if (string.IsNullOrWhiteSpace(chosenPath))
                throw new FileNotFoundException("يرجى اختيار مجلد اللعبة أولاً.");

            string p = chosenPath.Trim().Trim('"');
            if (File.Exists(p))
                p = Path.GetDirectoryName(p);

            string[] candidates =
            {
                p,
                Path.Combine(p, "Content"),
                Path.Combine(p, "Hollow Knight Silksong_Data"),
                Path.Combine(p, "Content", "Hollow Knight Silksong_Data"),
            };

            foreach (string c in candidates)
            {
                string ra = Path.Combine(c, "resources.assets");
                string fb = Path.Combine(c, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle");
                if (File.Exists(ra) && File.Exists(fb))
                    return c;
            }

            throw new FileNotFoundException(
                "لم يتم العثور على ملفات Hollow Knight: Silksong في هذا المسار.\n" +
                "اختر مجلد اللعبة الرئيسي (الذي يحتوي على Hollow Knight Silksong.exe أو مجلد Content أو Hollow Knight Silksong_Data).");
        }

        public static string DetectGameDir()
        {
            var candidates = new List<string>();
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { drives = new DriveInfo[0]; }

            foreach (DriveInfo d in drives)
            {
                if (d.DriveType != DriveType.Fixed) continue;
                string root = d.RootDirectory.FullName;
                candidates.Add(Path.Combine(root, "XboxGames", "Hollow Knight- Silksong", "Content"));
                candidates.Add(Path.Combine(root, "XboxGames", "Hollow Knight Silksong", "Content"));
                candidates.Add(Path.Combine(root, "Program Files (x86)", "Steam", "steamapps", "common", "Hollow Knight Silksong"));
                candidates.Add(Path.Combine(root, "Program Files", "Steam", "steamapps", "common", "Hollow Knight Silksong"));
                candidates.Add(Path.Combine(root, "SteamLibrary", "steamapps", "common", "Hollow Knight Silksong"));
                candidates.Add(Path.Combine(root, "GOG Games", "Hollow Knight Silksong"));
                candidates.Add(Path.Combine(root, "Games", "Hollow Knight Silksong"));
                candidates.Add(Path.Combine(root, "Games", "Hollow Knight- Silksong"));
                candidates.Add(Path.Combine(root, "Hollow Knight Silksong"));
                candidates.Add(Path.Combine(root, "Hollow Knight- Silksong"));

                // Read Steam libraryfolders.vdf if present
                string[] vdfs =
                {
                    Path.Combine(root, "Program Files (x86)", "Steam", "steamapps", "libraryfolders.vdf"),
                    Path.Combine(root, "SteamLibrary", "steamapps", "libraryfolders.vdf"),
                };
                foreach (string vdf in vdfs)
                {
                    try
                    {
                        if (!File.Exists(vdf)) continue;
                        string txt = File.ReadAllText(vdf, Encoding.UTF8);
                        foreach (Match m in Regex.Matches(txt, "\"path\"\\s+\"([^\"]+)\""))
                        {
                            string lib = m.Groups[1].Value.Replace("\\\\", "\\");
                            candidates.Add(Path.Combine(lib, "steamapps", "common", "Hollow Knight Silksong"));
                        }
                    }
                    catch { }
                }
            }

            // Read Epic Games manifests
            try
            {
                string epicDir = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
                if (Directory.Exists(epicDir))
                {
                    foreach (string f in Directory.GetFiles(epicDir, "*.item"))
                    {
                        try
                        {
                            string txt = File.ReadAllText(f, Encoding.UTF8);
                            if (txt.IndexOf("Silksong", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            Match m = Regex.Match(txt, "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"");
                            if (m.Success) candidates.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
                        }
                        catch { }
                    }
                }
            }
            catch { }

            foreach (string c in candidates)
            {
                try
                {
                    if (Directory.Exists(c)) return ResolveDataDir(c);
                }
                catch { }
            }
            return "";
        }

        private static string SerializeEntriesXml(Dictionary<string, string> entries)
        {
            var sb = new StringBuilder(entries.Count * 64);
            sb.Append("<entries>\n");
            foreach (KeyValuePair<string, string> kv in entries)
            {
                sb.Append("<entry name=\"");
                sb.Append(SecurityElement.Escape(kv.Key));
                sb.Append("\">");
                sb.Append(SecurityElement.Escape(kv.Value));
                sb.Append("</entry>\n");
            }
            sb.Append("</entries>");
            string xml = sb.ToString();
            // Validate XML well-formedness
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            return xml;
        }

        private static Dictionary<string, string> ParseEntriesXml(string xml)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            XmlNodeList nodes = doc.SelectNodes("/entries/entry");
            if (nodes != null)
            {
                foreach (XmlNode node in nodes)
                {
                    XmlAttribute attr = node.Attributes["name"];
                    if (attr != null) dict[attr.Value] = node.InnerText ?? "";
                }
            }
            return dict;
        }

        private static string GetTmpAssetName(byte[] raw)
        {
            if (raw.Length < 36) return "";
            int nlen = BitConverter.ToInt32(raw, 28);
            if (nlen <= 0 || nlen > 64 || 32 + nlen > raw.Length) return "";
            return Encoding.UTF8.GetString(raw, 32, nlen);
        }

        private static byte[] PatchTmpFallback(byte[] raw, byte[] fiBytes, int glyphCount, byte[] glyphBytes)
        {
            int p = 28;
            int nlen = BitConverter.ToInt32(raw, p); p += 4 + ((nlen + 3) & ~3);
            p += 4 + 12 + 8; // hashCode + material PPtr + materialHashCode + fontAssetType
            int fnlen = BitConverter.ToInt32(raw, p); p += 4 + ((fnlen + 3) & ~3);
            int fiOffset = p;
            p += 18 * 4;
            byte[] atlasPptr = new byte[12];
            Buffer.BlockCopy(raw, p, atlasPptr, 0, 12); p += 12;
            int gc = BitConverter.ToInt32(raw, p); p += 4 + gc * 36;
            int kc = BitConverter.ToInt32(raw, p); p += 4 + kc * 12;
            int trailLen = raw.Length - p;

            using (var ms = new MemoryStream())
            {
                ms.Write(raw, 0, fiOffset);
                byte[] fiCopy = (byte[])fiBytes.Clone();
                Buffer.BlockCopy(BitConverter.GetBytes(glyphCount), 0, fiCopy, 8, 4); // CharacterCount field #2
                ms.Write(fiCopy, 0, 72);
                ms.Write(atlasPptr, 0, 12);
                ms.Write(BitConverter.GetBytes(glyphCount), 0, 4);
                ms.Write(glyphBytes, 0, glyphBytes.Length);
                ms.Write(BitConverter.GetBytes(0), 0, 4); // 0 kerningPairs
                ms.Write(raw, p, trailLen);
                return ms.ToArray();
            }
        }

        private static byte[] AppendFallbackPptr(byte[] raw, long fallbackPid)
        {
            int p = 28;
            int nlen = BitConverter.ToInt32(raw, p); p += 4 + ((nlen + 3) & ~3);
            p += 4 + 12 + 8;
            int fnlen = BitConverter.ToInt32(raw, p); p += 4 + ((fnlen + 3) & ~3);
            p += 18 * 4 + 12;
            int gc = BitConverter.ToInt32(raw, p); p += 4 + gc * 36;
            int kc = BitConverter.ToInt32(raw, p); p += 4 + kc * 12 + 12;
            int fbOff = p;
            int fbc = BitConverter.ToInt32(raw, fbOff); p += 4;
            for (int i = 0; i < fbc; i++)
            {
                long existingPid = BitConverter.ToInt64(raw, p + i * 12 + 4);
                if (existingPid == fallbackPid) return raw;
            }
            int ins = p + fbc * 12;
            using (var ms = new MemoryStream(raw.Length + 12))
            {
                ms.Write(raw, 0, fbOff);
                ms.Write(BitConverter.GetBytes(fbc + 1), 0, 4);
                ms.Write(raw, p, ins - p);
                ms.Write(BitConverter.GetBytes(0), 0, 4);
                ms.Write(BitConverter.GetBytes(fallbackPid), 0, 8);
                ms.Write(raw, ins, raw.Length - ins);
                return ms.ToArray();
            }
        }

        private static Stream OpenEmbeddedPack()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            Stream s = asm.GetManifestResourceStream("patch_data.zip");
            if (s != null) return s;
            string diskZip = Path.Combine(Path.GetDirectoryName(asm.Location), "patch_data.zip");
            if (File.Exists(diskZip)) return File.OpenRead(diskZip);
            throw new FileNotFoundException("ملف البيانات patch_data.zip غير موجود داخل المثبّت.");
        }

        public static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "");
            }
        }

        public static void InstallPatch(string gameRoot, Action<string> log)
        {
            InstallPatch(gameRoot, log, null);
        }

        public static void InstallPatch(string gameRoot, Action<string> log, Action<int> progress)
        {
            string dataDir = ResolveDataDir(gameRoot);
            string raPath = Path.Combine(dataDir, "resources.assets");
            string fbPath = Path.Combine(dataDir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle");
            string backupDir = Path.Combine(Path.GetDirectoryName(dataDir), "ArabicPatch_Backup");
            Directory.CreateDirectory(backupDir);
            string bkRa = Path.Combine(backupDir, "resources.assets");
            string bkFb = Path.Combine(backupDir, "fonts_assets_russian.bundle");

            if (progress != null) progress(10);
            if (!File.Exists(bkRa) || !File.Exists(bkFb))
            {
                log("جاري حفظ نسخة احتياطية...");
                File.Copy(raPath, bkRa, true);
                File.Copy(fbPath, bkFb, true);
            }
            else
            {
                log("جاري تجهيز الملفات...");
            }
            if (progress != null) progress(25);

            byte[] fontPackBytes;
            var translations = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            using (Stream zStream = OpenEmbeddedPack())
            using (var zip = new ZipArchive(zStream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry fontEntry = zip.GetEntry("font_pack.bin");
                if (fontEntry == null) throw new InvalidDataException("Missing font_pack.bin in patch_data.zip");
                using (Stream es = fontEntry.Open())
                using (var ms = new MemoryStream())
                {
                    es.CopyTo(ms);
                    fontPackBytes = ms.ToArray();
                }

                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    if (!entry.FullName.StartsWith("translations_ar/", StringComparison.OrdinalIgnoreCase) ||
                        !entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string sheetName = Path.GetFileNameWithoutExtension(entry.FullName);
                    using (var sr = new StreamReader(entry.Open(), Encoding.UTF8))
                    {
                        translations[sheetName] = SimpleJson.ParseFlatObject(sr.ReadToEnd());
                    }
                }
            }

            log("جاري تطبيق التعريب...");
            if (progress != null) progress(45);
            var sf = new SerializedFileV22(File.ReadAllBytes(bkRa));
            var enSheets = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            var ruPids = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (SerializedObjectEntry obj in sf.Objects)
            {
                if (obj.ClassId != 49) continue;
                string name, script;
                UnityCrypto.ParseTextAsset(obj.RawData, out name, out script);
                if (name.StartsWith("EN_", StringComparison.Ordinal))
                {
                    enSheets[name.Substring(3)] = ParseEntriesXml(UnityCrypto.DecryptSheetB64(script));
                }
                else if (name.StartsWith("RU_", StringComparison.Ordinal))
                {
                    ruPids[name.Substring(3)] = obj.PathId;
                }
            }

            var replacements = new Dictionary<long, byte[]>();
            int arCount = 0;
            foreach (KeyValuePair<string, Dictionary<string, string>> kv in enSheets)
            {
                string sheet = kv.Key;
                long ruPid;
                if (!ruPids.TryGetValue(sheet, out ruPid)) continue;

                var outEntries = new Dictionary<string, string>(StringComparer.Ordinal);
                Dictionary<string, string> arSheet;
                if (translations.TryGetValue(sheet, out arSheet))
                {
                    foreach (KeyValuePair<string, string> e in kv.Value)
                    {
                        string arVal;
                        if (IsKeepEnglishKey(e.Key) || !arSheet.TryGetValue(e.Key, out arVal))
                        {
                            outEntries[e.Key] = e.Value;
                            continue;
                        }
                        int maxChars;
                        bool alignRight;
                        GetWrapConfig(sheet, e.Key, out maxChars, out alignRight);
                        string proc = ArabicShaper.ProcessSilksongText(arVal, maxChars);
                        if (alignRight && proc.Length > 0 && ArabicShaper.HasArabicAnyRe.IsMatch(proc))
                            proc = "<align=right>" + proc + "</align>";
                        outEntries[e.Key] = proc;
                    }
                    arCount++;
                }
                else
                {
                    foreach (KeyValuePair<string, string> e in kv.Value)
                        outEntries[e.Key] = e.Value;
                    if (sheet == "MainMenu")
                        outEntries["LANG_CURRENT"] = "Arabic (Dialogues)";
                }

                string xml = SerializeEntriesXml(outEntries);
                string enc = UnityCrypto.EncryptSheetB64(xml);
                replacements[ruPid] = UnityCrypto.BuildTextAsset("RU_" + sheet, enc);
            }

            byte[] newRa = sf.Rebuild(replacements);
            File.WriteAllBytes(raPath, newRa);
            if (progress != null) progress(75);

            log("جاري تثبيت الخط العربي...");
            byte[] titleFi = new byte[72];
            byte[] bodyFi = new byte[72];
            int fp = 0;
            Buffer.BlockCopy(fontPackBytes, fp, titleFi, 0, 72); fp += 72;
            Buffer.BlockCopy(fontPackBytes, fp, bodyFi, 0, 72); fp += 72;
            int titleGc = BitConverter.ToInt32(fontPackBytes, fp); fp += 4;
            byte[] titleGlyphs = new byte[titleGc * 36];
            Buffer.BlockCopy(fontPackBytes, fp, titleGlyphs, 0, titleGlyphs.Length); fp += titleGlyphs.Length;
            int bodyGc = BitConverter.ToInt32(fontPackBytes, fp); fp += 4;
            byte[] bodyGlyphs = new byte[bodyGc * 36];
            Buffer.BlockCopy(fontPackBytes, fp, bodyGlyphs, 0, bodyGlyphs.Length); fp += bodyGlyphs.Length;
            byte[] titleAtlas = new byte[1048576];
            byte[] bodyAtlas = new byte[1048576];
            Buffer.BlockCopy(fontPackBytes, fp, titleAtlas, 0, 1048576); fp += 1048576;
            Buffer.BlockCopy(fontPackBytes, fp, bodyAtlas, 0, 1048576);

            var bundle = new UnityFSBundle(File.ReadAllBytes(bkFb));
            var fsf = new SerializedFileV22(bundle.NodeBlobs[0]);
            var byName = new Dictionary<string, SerializedObjectEntry>(StringComparer.Ordinal);
            var byPid = new Dictionary<long, SerializedObjectEntry>();
            foreach (SerializedObjectEntry o in fsf.Objects)
            {
                byPid[o.PathId] = o;
                if (o.ClassId == 114)
                {
                    string mn = GetTmpAssetName(o.RawData);
                    if (mn.Length > 0) byName[mn] = o;
                }
            }

            SerializedObjectEntry oBody = byName.ContainsKey("russian_body") ? byName["russian_body"] : byPid[FallbackPidBody];
            SerializedObjectEntry oBodyFb = byName.ContainsKey("russian_body_fallback") ? byName["russian_body_fallback"] : byPid[FallbackPidBodyFb];
            SerializedObjectEntry oTitle = byName.ContainsKey("russian_title") ? byName["russian_title"] : byPid[FallbackPidTitle];
            SerializedObjectEntry oTitleFb = byName.ContainsKey("russian_title_fallback") ? byName["russian_title_fallback"] : byPid[FallbackPidTitleFb];

            var fontRepl = new Dictionary<long, byte[]>
            {
                { oBodyFb.PathId, PatchTmpFallback(oBodyFb.RawData, bodyFi, bodyGc, bodyGlyphs) },
                { oTitleFb.PathId, PatchTmpFallback(oTitleFb.RawData, titleFi, titleGc, titleGlyphs) },
                { oBody.PathId, AppendFallbackPptr(oBody.RawData, oBodyFb.PathId) },
                { oTitle.PathId, AppendFallbackPptr(oTitle.RawData, oTitleFb.PathId) },
            };

            byte[] ress = (byte[])bundle.NodeBlobs[1].Clone();
            Buffer.BlockCopy(titleAtlas, 0, ress, 0, 1048576);
            Buffer.BlockCopy(bodyAtlas, 0, ress, 1048576, 1048576);
            bundle.NodeBlobs[0] = fsf.Rebuild(fontRepl);
            bundle.NodeBlobs[1] = ress;

            File.WriteAllBytes(fbPath, bundle.Write());
            if (progress != null) progress(100);
            log("تم التثبيت بنجاح — اختر Arabic (Dialogues) من إعدادات اللغة.");
        }

        public static void UninstallPatch(string gameRoot, Action<string> log)
        {
            UninstallPatch(gameRoot, log, null);
        }

        public static void UninstallPatch(string gameRoot, Action<string> log, Action<int> progress)
        {
            if (progress != null) progress(25);
            string dataDir = ResolveDataDir(gameRoot);
            string raPath = Path.Combine(dataDir, "resources.assets");
            string fbPath = Path.Combine(dataDir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle");
            string backupDir = Path.Combine(Path.GetDirectoryName(dataDir), "ArabicPatch_Backup");
            string bkRa = Path.Combine(backupDir, "resources.assets");
            string bkFb = Path.Combine(backupDir, "fonts_assets_russian.bundle");
            if (!File.Exists(bkRa) || !File.Exists(bkFb))
                throw new FileNotFoundException("لا توجد نسخة احتياطية للاستعادة.");
            if (progress != null) progress(65);
            File.Copy(bkRa, raPath, true);
            File.Copy(bkFb, fbPath, true);
            if (progress != null) progress(100);
            log("تمت استعادة الملفات الأصلية بنجاح.");
        }

        public static void RunCliTest(string tempDir)
        {
            string origRaHash = Sha256File(Path.Combine(tempDir, "resources.assets"));
            string origFbHash = Sha256File(Path.Combine(tempDir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle"));

            InstallPatch(tempDir, delegate(string m) { Console.WriteLine(m); });

            string newRaHash = Sha256File(Path.Combine(tempDir, "resources.assets"));
            string newFbHash = Sha256File(Path.Combine(tempDir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle"));
            if (newRaHash == origRaHash || newFbHash == origFbHash)
                throw new Exception("Files were not modified by InstallPatch.");

            var sf = new SerializedFileV22(File.ReadAllBytes(Path.Combine(tempDir, "resources.assets")));
            bool foundLang = false;
            foreach (SerializedObjectEntry o in sf.Objects)
            {
                if (o.ClassId != 49) continue;
                string name, script;
                UnityCrypto.ParseTextAsset(o.RawData, out name, out script);
                if (name == "RU_MainMenu")
                {
                    string xml = UnityCrypto.DecryptSheetB64(script);
                    if (xml.Contains("Arabic (Dialogues)")) foundLang = true;
                }
            }
            if (!foundLang) throw new Exception("RU_MainMenu missing Arabic (Dialogues).");

            var fb = new UnityFSBundle(File.ReadAllBytes(Path.Combine(tempDir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle")));
            var fsf = new SerializedFileV22(fb.NodeBlobs[0]);
            if (fsf.Objects.Count != 21) throw new Exception("Unexpected object count in patched font bundle: " + fsf.Objects.Count);

            UninstallPatch(tempDir, delegate(string m) { Console.WriteLine(m); });

            if (Sha256File(Path.Combine(tempDir, "resources.assets")) != origRaHash)
                throw new Exception("resources.assets hash mismatch after uninstall!");
            if (Sha256File(Path.Combine(tempDir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle")) != origFbHash)
                throw new Exception("fonts_assets_russian.bundle hash mismatch after uninstall!");

            Console.WriteLine("C# SilksongArabicSetup CLI roundtrip test PASSED (install + uninstall hashes exact)");
        }
    }

    // ---------- Minimal Flat Progress Bar ----------
    sealed class FlatProgressBar : Control
    {
        private int _value;
        public Color TrackColor { get; set; }
        public Color FillColor { get; set; }

        public int Value
        {
            get { return _value; }
            set
            {
                int v = value < 0 ? 0 : (value > 100 ? 100 : value);
                if (v != _value)
                {
                    _value = v;
                    Invalidate();
                }
            }
        }

        public FlatProgressBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            TrackColor = Color.FromArgb(14, 16, 22);
            FillColor = Color.FromArgb(201, 75, 75);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var bg = new SolidBrush(TrackColor))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            if (_value > 0)
            {
                int w = (int)(ClientRectangle.Width * (_value / 100.0));
                if (w > 0)
                {
                    using (var fg = new SolidBrush(FillColor))
                        e.Graphics.FillRectangle(fg, 0, 0, w, ClientRectangle.Height);
                }
            }
        }
    }

    // ---------- Clean Finished-Product Dark WinForms UI ----------
    sealed class SetupForm : Form
    {
        private readonly TextBox _pathBox;
        private readonly Label _lblBadge;
        private readonly Label _lblStatus;
        private readonly FlatProgressBar _progressBar;
        private readonly Button _btnInstall;
        private readonly Button _btnRestore;
        private readonly Button _btnBrowseFolder;
        private readonly Button _btnBrowseExe;

        private static readonly Color BgMain = Color.FromArgb(19, 21, 27);
        private static readonly Color BgCard = Color.FromArgb(28, 31, 40);
        private static readonly Color BorderCard = Color.FromArgb(46, 51, 64);
        private static readonly Color TextMain = Color.FromArgb(240, 236, 228);
        private static readonly Color TextMuted = Color.FromArgb(156, 163, 178);
        private static readonly Color Accent = Color.FromArgb(201, 75, 75);
        private static readonly Color AccentHover = Color.FromArgb(219, 90, 90);
        private static readonly Color BtnDark = Color.FromArgb(40, 45, 57);
        private static readonly Color BtnDarkHover = Color.FromArgb(54, 60, 75);
        private static readonly Color OkGreen = Color.FromArgb(95, 205, 130);
        private static readonly Color WarnAmber = Color.FromArgb(235, 185, 90);
        private static readonly Color ErrRed = Color.FromArgb(235, 105, 105);

        public SetupForm()
        {
            Text = "Silksong Arabic Setup";
            ClientSize = new Size(540, 302);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = BgMain;
            ForeColor = TextMain;
            Font = new Font("Segoe UI", 9F);

            // Top crimson accent strip
            var accentStrip = new Panel
            {
                BackColor = Accent,
                Bounds = new Rectangle(0, 0, 540, 3)
            };
            Controls.Add(accentStrip);

            // Header title & subtitle (separated LTR English + RTL Arabic for clean BiDi)
            var title = new Label
            {
                Text = "Hollow Knight: Silksong",
                Font = new Font("Segoe UI", 16F, FontStyle.Bold),
                ForeColor = TextMain,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(20, 18, 500, 32)
            };
            Controls.Add(title);

            var subtitle = new Label
            {
                Text = "التعريب العربي  ·  الإصدار 1.2",
                Font = new Font("Segoe UI", 9.5F),
                ForeColor = TextMuted,
                RightToLeft = RightToLeft.Yes,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Bounds = new Rectangle(20, 50, 500, 22)
            };
            Controls.Add(subtitle);

            // Game folder card
            var card = new Panel
            {
                BackColor = BgCard,
                Bounds = new Rectangle(24, 88, 492, 100)
            };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderCard))
                    e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            };
            Controls.Add(card);

            var lblPath = new Label
            {
                Text = "مجلد اللعبة",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = TextMain,
                RightToLeft = RightToLeft.Yes,
                TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(320, 10, 156, 22)
            };
            card.Controls.Add(lblPath);

            _lblBadge = new Label
            {
                Font = new Font("Segoe UI", 8.5F),
                RightToLeft = RightToLeft.Yes,
                TextAlign = ContentAlignment.MiddleRight,
                Bounds = new Rectangle(16, 10, 240, 22)
            };
            card.Controls.Add(_lblBadge);

            // Path input container with subtle border
            var inputFrame = new Panel
            {
                BackColor = Color.FromArgb(14, 16, 22),
                Bounds = new Rectangle(16, 38, 360, 28)
            };
            inputFrame.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(BorderCard))
                    e.Graphics.DrawRectangle(pen, 0, 0, inputFrame.Width - 1, inputFrame.Height - 1);
            };
            card.Controls.Add(inputFrame);

            _pathBox = new TextBox
            {
                Font = new Font("Consolas", 8.5F),
                BackColor = Color.FromArgb(14, 16, 22),
                ForeColor = TextMain,
                BorderStyle = BorderStyle.None,
                Bounds = new Rectangle(8, 7, 344, 16)
            };
            _pathBox.TextChanged += delegate { UpdatePathBadge(); };
            inputFrame.Controls.Add(_pathBox);

            _btnBrowseFolder = MakeSecondaryButton("استعراض", new Rectangle(384, 38, 92, 28));
            _btnBrowseFolder.Click += OnBrowseFolder;
            card.Controls.Add(_btnBrowseFolder);

            _btnBrowseExe = new Button
            {
                Text = "اختيار ملف اللعبة مباشرة",
                Font = new Font("Segoe UI", 8.2F),
                ForeColor = TextMuted,
                BackColor = BgCard,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                RightToLeft = RightToLeft.Yes,
                TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(306, 70, 170, 24)
            };
            _btnBrowseExe.FlatAppearance.BorderSize = 0;
            _btnBrowseExe.FlatAppearance.MouseOverBackColor = BgCard;
            _btnBrowseExe.FlatAppearance.MouseDownBackColor = BgCard;
            _btnBrowseExe.MouseEnter += delegate { _btnBrowseExe.ForeColor = TextMain; };
            _btnBrowseExe.MouseLeave += delegate { _btnBrowseExe.ForeColor = TextMuted; };
            _btnBrowseExe.Click += OnBrowseExe;
            card.Controls.Add(_btnBrowseExe);

            // Progress bar + single status line
            _progressBar = new FlatProgressBar
            {
                Bounds = new Rectangle(24, 206, 492, 5),
                Value = 0
            };
            Controls.Add(_progressBar);

            _lblStatus = new Label
            {
                Text = "جاهز للتثبيت",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = TextMuted,
                RightToLeft = RightToLeft.Yes,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Bounds = new Rectangle(24, 216, 492, 22)
            };
            Controls.Add(_lblStatus);

            // Bottom action buttons (pure Arabic + RightToLeft.Yes)
            _btnRestore = MakeSecondaryButton("استعادة الأصل", new Rectangle(24, 246, 150, 38));
            _btnRestore.Font = new Font("Segoe UI", 9.5F);
            _btnRestore.Click += delegate { RunAction(Patcher.UninstallPatch, "تمت الاستعادة"); };
            Controls.Add(_btnRestore);

            _btnInstall = new Button
            {
                Text = "تثبيت التعريب",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                BackColor = Accent,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                RightToLeft = RightToLeft.Yes,
                Bounds = new Rectangle(316, 246, 200, 38)
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.MouseEnter += delegate { if (_btnInstall.Enabled) _btnInstall.BackColor = AccentHover; };
            _btnInstall.MouseLeave += delegate { _btnInstall.BackColor = Accent; };
            _btnInstall.Click += delegate { RunAction(Patcher.InstallPatch, "تم التثبيت"); };
            Controls.Add(_btnInstall);

            // Trigger auto-detect and prevent auto-selecting path text
            string detected = Patcher.DetectGameDir();
            _pathBox.Text = detected;
            UpdatePathBadge();
            Shown += delegate
            {
                _pathBox.SelectionStart = 0;
                _pathBox.SelectionLength = 0;
                ActiveControl = _btnInstall;
            };
        }

        private static Button MakeSecondaryButton(string text, Rectangle bounds)
        {
            var btn = new Button
            {
                Text = text,
                Font = new Font("Segoe UI", 9F),
                BackColor = BtnDark,
                ForeColor = TextMain,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                RightToLeft = RightToLeft.Yes,
                Bounds = bounds
            };
            btn.FlatAppearance.BorderColor = BorderCard;
            btn.MouseEnter += delegate { if (btn.Enabled) btn.BackColor = BtnDarkHover; };
            btn.MouseLeave += delegate { btn.BackColor = BtnDark; };
            return btn;
        }

        private void UpdatePathBadge()
        {
            string val = _pathBox.Text.Trim();
            if (val.Length == 0)
            {
                _lblBadge.Text = "●  غير محدد";
                _lblBadge.ForeColor = WarnAmber;
                return;
            }
            try
            {
                Patcher.ResolveDataDir(val);
                _lblBadge.Text = "●  جاهز للتثبيت";
                _lblBadge.ForeColor = OkGreen;
            }
            catch
            {
                _lblBadge.Text = "●  مجلد غير صالح";
                _lblBadge.ForeColor = ErrRed;
            }
        }

        private void OnBrowseFolder(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "اختر مجلد اللعبة";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    _pathBox.Text = dlg.SelectedPath;
            }
        }

        private void OnBrowseExe(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog())
            {
                dlg.Title = "اختر ملف اللعبة";
                dlg.Filter = "Silksong Executable (*.exe)|*.exe";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    _pathBox.Text = Path.GetDirectoryName(dlg.FileName);
            }
        }

        private void SetStatus(string msg, Color color)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string, Color>(SetStatus), msg, color);
                return;
            }
            _lblStatus.Text = msg;
            _lblStatus.ForeColor = color;
        }

        private void SetProgress(int value)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<int>(SetProgress), value);
                return;
            }
            _progressBar.Value = value;
        }

        private void SetButtonsEnabled(bool enabled)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<bool>(SetButtonsEnabled), enabled);
                return;
            }
            _btnInstall.Enabled = enabled;
            _btnRestore.Enabled = enabled;
            _btnBrowseFolder.Enabled = enabled;
            _btnBrowseExe.Enabled = enabled;
        }

        private void RunAction(Action<string, Action<string>, Action<int>> action, string doneTitle)
        {
            string target = _pathBox.Text.Trim();
            if (target.Length == 0)
            {
                SetStatus("اختر مجلد اللعبة أولاً", WarnAmber);
                return;
            }

            SetButtonsEnabled(false);
            SetProgress(0);
            var thread = new Thread(delegate()
            {
                try
                {
                    action(target, delegate(string m) { SetStatus(m, TextMuted); }, SetProgress);
                    SetStatus(doneTitle + " بنجاح", OkGreen);
                    BeginInvoke(new Action(delegate()
                    {
                        MessageBox.Show(this,
                            doneTitle == "تم التثبيت"
                                ? "تم تثبيت التعريب بنجاح.\nمن إعدادات اللغة داخل اللعبة اختر: Arabic (Dialogues)"
                                : "تمت استعادة ملفات اللعبة الأصلية بنجاح.",
                            doneTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }));
                }
                catch (Exception ex)
                {
                    SetProgress(0);
                    SetStatus(ex.Message, ErrRed);
                    BeginInvoke(new Action(delegate()
                    {
                        MessageBox.Show(this, ex.Message, "تعذّر إكمال العملية", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }));
                }
                finally
                {
                    SetButtonsEnabled(true);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }
    }
}
