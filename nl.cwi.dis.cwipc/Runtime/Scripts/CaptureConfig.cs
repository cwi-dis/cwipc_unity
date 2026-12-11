using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Cwipc
{
    /// <summary>
    /// The capture setup from a capturer's JSON configuration (the cameraconfig) (#111): which cameras there are and
    /// where they stand, in capture coordinates as the rest of Unity sees them (X mirrored, like HeadDetection and
    /// the PointCloudRenderer). Pure, so it can be tested in EditMode.
    /// </summary>
    public static class CaptureConfig
    {
        /// <summary>
        /// The capture setup described by a cameraconfig, or null if it can't be read or has no enabled cameras.
        /// Disabled cameras are left out. A camera's position is the translation of its trafo (camera coordinates
        /// to capture coordinates), its viewing direction the trafo's third column (the camera looks along its +Z).
        /// The primary camera is the first enabled one. The target is x=z=0 (the centre of the capture area; with
        /// one camera the calibration puts it in front of the camera).
        /// </summary>
        public static CaptureSetup? FromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            object root;
            try
            {
                root = new MiniJsonParser(json).Parse();
            }
            catch (FormatException)
            {
                return null;
            }
            if (!(root is Dictionary<string, object> config)) return null;
            if (!config.TryGetValue("camera", out object camerasObject) || !(camerasObject is List<object> cameras)) return null;
            var positions = new List<Vector3>();
            var forwards = new List<Vector3>();
            foreach (var c in cameras)
            {
                if (!(c is Dictionary<string, object> camera)) continue;
                if (camera.TryGetValue("disabled", out object disabled) && disabled is bool d && d) continue;
                if (!camera.TryGetValue("trafo", out object trafoObject) || !(trafoObject is List<object> rows) || rows.Count < 3) continue;
                float[,] m = new float[3, 4];
                bool ok = true;
                for (int r = 0; r < 3 && ok; r++)
                {
                    if (!(rows[r] is List<object> row) || row.Count < 4) { ok = false; break; }
                    for (int col = 0; col < 4; col++)
                    {
                        if (row[col] is double v) m[r, col] = (float)v;
                        else { ok = false; break; }
                    }
                }
                if (!ok) continue;
                // cwipc is right-handed, Unity left-handed: mirror X.
                positions.Add(new Vector3(-m[0, 3], m[1, 3], m[2, 3]));
                forwards.Add(new Vector3(-m[0, 2], m[1, 2], m[2, 2]).normalized);
            }
            if (positions.Count == 0) return null;
            return new CaptureSetup
            {
                cameraCount = positions.Count,
                targetPositionInCapture = Vector3.zero,
                primaryCameraPositionInCapture = positions[0],
                cameraPositionsInCapture = positions.ToArray(),
                cameraForwardsInCapture = forwards.ToArray(),
            };
        }

        /// <summary>
        /// A minimal JSON parser: objects become Dictionary&lt;string, object&gt;, arrays List&lt;object&gt;, numbers
        /// double, plus string, bool and null. Enough for a cameraconfig; Unity's JsonUtility can't read the trafo
        /// (an array of arrays).
        /// </summary>
        class MiniJsonParser
        {
            readonly string s;
            int i;

            public MiniJsonParser(string json) { s = json; }

            public object Parse()
            {
                object v = Value();
                SkipWhitespace();
                if (i != s.Length) throw new FormatException("trailing characters");
                return v;
            }

            void SkipWhitespace()
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            }

            char Peek()
            {
                SkipWhitespace();
                if (i >= s.Length) throw new FormatException("unexpected end");
                return s[i];
            }

            void Expect(char c)
            {
                if (Peek() != c) throw new FormatException($"expected '{c}' at {i}");
                i++;
            }

            object Value()
            {
                char c = Peek();
                if (c == '{') return Object();
                if (c == '[') return Array();
                if (c == '"') return String();
                if (c == 't' || c == 'f' || c == 'n') return Literal();
                return Number();
            }

            Dictionary<string, object> Object()
            {
                var d = new Dictionary<string, object>();
                Expect('{');
                if (Peek() == '}') { i++; return d; }
                while (true)
                {
                    string key = String();
                    Expect(':');
                    d[key] = Value();
                    char c = Peek();
                    i++;
                    if (c == '}') return d;
                    if (c != ',') throw new FormatException($"expected ',' or '}}' at {i - 1}");
                }
            }

            List<object> Array()
            {
                var l = new List<object>();
                Expect('[');
                if (Peek() == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value());
                    char c = Peek();
                    i++;
                    if (c == ']') return l;
                    if (c != ',') throw new FormatException($"expected ',' or ']' at {i - 1}");
                }
            }

            string String()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (i < s.Length)
                {
                    char c = s[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) break;
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new FormatException("bad \\u escape");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber));
                            i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
                throw new FormatException("unterminated string");
            }

            object Literal()
            {
                if (s.Substring(i).StartsWith("true")) { i += 4; return true; }
                if (s.Substring(i).StartsWith("false")) { i += 5; return false; }
                if (s.Substring(i).StartsWith("null")) { i += 4; return null; }
                throw new FormatException($"bad literal at {i}");
            }

            double Number()
            {
                int start = i;
                while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
                if (i == start) throw new FormatException($"unexpected character at {i}");
                return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
