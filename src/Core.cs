// 한/영 자동 전환 - 핵심 로직 (UI/후킹과 무관, 테스트 가능)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace HanEngAuto
{
    /// <summary>입력 위치 표시의 계산 (화면과 무관해서 테스트 가능)</summary>
    public static class CaretMath
    {
        /// <summary>시간 기반 지수 감속: 프레임 간격이 달라도 같은 빠르기로 목표에 다가감</summary>
        public static float Ease(float from, float to, double dt, double tau) { return from + (to - from) * (float)(1 - Math.Exp(-dt / tau)); }

        /// <summary>
        /// 크롬 계열은 한글처럼 폭이 소수점인 글자 뒤에서 MSAA·UIA 캐럿 x 가 1px 씩 엇갈림. 둘 다 소수점을 버린 값이라 왼쪽으로만 틀림
        /// (측정: MSAA 488·UIA 489·실제 489 / 다른 배율 화면에서 MSAA 4653·UIA 4652·실제 4653) → 같은 자리(2px 안, 같은 줄)면 큰 쪽.
        /// </summary>
        public static Rectangle Refine(Rectangle msaa, Rectangle? uia)   // 두 값은 바꿔 넣어도 됨 (x 만 큰 쪽, 나머지는 첫 값)
        {
            if (!uia.HasValue) return msaa;
            Rectangle u = uia.Value;
            if (Math.Abs(u.X - msaa.X) > 2 || u.Bottom <= msaa.Top || u.Top >= msaa.Bottom) return msaa;
            return new Rectangle(Math.Max(u.X, msaa.X), msaa.Y, msaa.Width, msaa.Height);
        }
    }

    /// <summary>물리 키 한 번의 입력 (영문 알파벳 키 기준)</summary>
    public struct Stroke
    {
        public char Key;     // 'a'..'z'
        public bool Shift;
        public bool Caps;
        /// <summary>판단용: 쌍자음 뒤 Shift 를 덜 뗀 ㅒ/ㅖ 를 ㅐ/ㅔ 로 읽어 봄 (화면 글자는 바꾸지 않음)</summary>
        public bool ShiftSlip;

        public Stroke(char key, bool shift, bool caps)
        {
            Key = key; Shift = shift; Caps = caps; ShiftSlip = false;
        }

        /// <summary>바로 앞 글자가 Shift 로 친 쌍자음(Q W E R T)이고, 이 글자가 Shift 를 덜 뗀 ㅐ/ㅔ(O, P)인지</summary>
        public static bool IsShiftSlip(Stroke prev, char key, bool shift)
        {
            return shift && (key == 'o' || key == 'p') && prev.Shift && !prev.Caps && "qwert".IndexOf(prev.Key) >= 0;
        }

        public char EnglishChar
        {
            get { return (Shift ^ Caps) ? char.ToUpperInvariant(Key) : Key; }
        }
    }

    public struct Syllable
    {
        public string Text;
        public bool Complete;   // 초성+중성을 갖춘 완성형 글자인지
    }

    /// <summary>두벌식 자판 오토마타 (MS 한글 IME 동작에 맞춤)</summary>
    /// <summary>'항상 바꿀 단어'에 사용자가 적는 것은 '치는 모습', 저장은 예전처럼 '바뀐 뒤 모습'</summary>
    public static class ForceWord
    {
        /// <summary>치는 모습 → 바뀐 뒤 모습 (dot → 앳, 해 → go). 바꿀 수 없으면 ""</summary>
        public static string Target(string typed)
        {
            string t = (typed ?? "").Trim();
            if (t.Length == 0) return "";
            foreach (char c in t)
                if ((c >= 0xAC00 && c <= 0xD7A3) || (c >= 0x3131 && c <= 0x318E)) return Hangul.ToKeys(t).ToLowerInvariant();
            string keys = t.ToLowerInvariant();
            foreach (char c in keys) if (c < 'a' || c > 'z') return "";
            string h = Hangul.FromKeys(keys);
            return Hangul.ToKeys(h).ToLowerInvariant() == keys ? h : "";
        }
    }

    public static class Hangul
    {
        const string Keys = "qwertyuiopasdfghjklzxcvbnm";
        const string Jamo = "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ";
        const string ShiftKeys = "qwertop";
        const string ShiftJamo = "ㅃㅉㄸㄲㅆㅒㅖ";

        const string Cho = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
        const string Jung = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
        const string Jong = " ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";

        static readonly Dictionary<string, char> VowelComb = new Dictionary<string, char>
        {
            {"ㅗㅏ",'ㅘ'},{"ㅗㅐ",'ㅙ'},{"ㅗㅣ",'ㅚ'},{"ㅜㅓ",'ㅝ'},{"ㅜㅔ",'ㅞ'},{"ㅜㅣ",'ㅟ'},{"ㅡㅣ",'ㅢ'}
        };
        static readonly Dictionary<string, char> ConsComb = new Dictionary<string, char>
        {
            {"ㄱㅅ",'ㄳ'},{"ㄴㅈ",'ㄵ'},{"ㄴㅎ",'ㄶ'},{"ㄹㄱ",'ㄺ'},{"ㄹㅁ",'ㄻ'},{"ㄹㅂ",'ㄼ'},
            {"ㄹㅅ",'ㄽ'},{"ㄹㅌ",'ㄾ'},{"ㄹㅍ",'ㄿ'},{"ㄹㅎ",'ㅀ'},{"ㅂㅅ",'ㅄ'}
        };
        static readonly Dictionary<char, string> ConsSplit = new Dictionary<char, string>();

        // KS X 1001 완성형 2350자 (자주 쓰는 글자) 여부
        static readonly bool[] common = new bool[11172];

        static Hangul()
        {
            foreach (var kv in ConsComb) ConsSplit[kv.Value] = kv.Key;

            Encoding euc = Encoding.GetEncoding(51949, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("?"));
            for (int i = 0; i < 11172; i++)
            {
                byte[] b = euc.GetBytes(new[] { (char)(0xAC00 + i) });
                common[i] = b.Length == 2 && b[0] >= 0xB0 && b[0] <= 0xC8;
            }
        }

        public static bool IsVowel(char c) { return Jung.IndexOf(c) >= 0; }

        public static char ToJamo(Stroke s)
        {
            if (s.Shift && !s.ShiftSlip)
            {
                int i = ShiftKeys.IndexOf(s.Key);
                if (i >= 0) return ShiftJamo[i];
            }
            return Jamo[Keys.IndexOf(s.Key)];
        }

        public static bool IsCommonSyllable(char c)
        {
            int i = c - 0xAC00;
            return i >= 0 && i < 11172 && common[i];
        }

        public static string Join(List<Syllable> list)
        {
            var sb = new StringBuilder();
            foreach (var s in list) sb.Append(s.Text);
            return sb.ToString();
        }

        static readonly Dictionary<char, string> VowelSplit = new Dictionary<char, string>
        {
            {'ㅘ',"ㅗㅏ"},{'ㅙ',"ㅗㅐ"},{'ㅚ',"ㅗㅣ"},{'ㅝ',"ㅜㅓ"},{'ㅞ',"ㅜㅔ"},{'ㅟ',"ㅜㅣ"},{'ㅢ',"ㅡㅣ"}
        };

        /// <summary>한글/영문 문자열을 두벌식 자판에서 누르는 키 문자열로 바꿈 (안녕 → dkssud)</summary>
        public static string ToKeys(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s ?? "")
            {
                int i = ch - 0xAC00;
                if (i >= 0 && i < 11172)
                {
                    AppendJamo(sb, Cho[i / 588]);
                    AppendJamo(sb, Jung[(i % 588) / 28]);
                    if (i % 28 > 0) AppendJamo(sb, Jong[i % 28]);
                }
                else if (ch < 128 && char.IsLetter(ch)) sb.Append(char.ToLowerInvariant(ch));
                else AppendJamo(sb, ch);
            }
            return sb.ToString();
        }

        static void AppendJamo(StringBuilder sb, char j) { AppendJamo(sb, j, false); }

        static void AppendJamo(StringBuilder sb, char j, bool shiftUpper)
        {
            string parts;
            if (VowelSplit.TryGetValue(j, out parts) || ConsSplit.TryGetValue(j, out parts))
            {
                foreach (char p in parts) AppendJamo(sb, p, shiftUpper);
                return;
            }
            int k = ShiftJamo.IndexOf(j);
            if (k >= 0) { sb.Append(shiftUpper ? char.ToUpperInvariant(ShiftKeys[k]) : ShiftKeys[k]); return; }
            k = Jamo.IndexOf(j);
            if (k >= 0) sb.Append(Keys[k]);
        }

        public static bool IsHangulChar(char c) { return (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0x3131 && c <= 0x318E); }

        /// <summary>
        /// 선택한 글 통째로 변환. 한글이 들어 있으면 한글 → 영문 자판, 없으면 영문 → 한글.
        /// 숫자·기호·띄어쓰기·줄바꿈은 그대로 두고, 쌍자음(ㅃ)은 대문자(Q)로 / 대문자(Q)는 쌍자음(ㅃ)으로 바꿈.
        /// </summary>
        public static string ConvertText(string s, out bool toHangul)
        {
            toHangul = true;
            foreach (char c in s) if (IsHangulChar(c)) { toHangul = false; break; }
            var sb = new StringBuilder(s.Length * 2);
            if (!toHangul)
            {
                foreach (char ch in s)
                {
                    int i = ch - 0xAC00;
                    if (i >= 0 && i < 11172)
                    {
                        AppendJamo(sb, Cho[i / 588], true);
                        AppendJamo(sb, Jung[(i % 588) / 28], true);
                        if (i % 28 > 0) AppendJamo(sb, Jong[i % 28], true);
                    }
                    else if (ch >= 0x3131 && ch <= 0x318E) AppendJamo(sb, ch, true);
                    else sb.Append(ch);
                }
                return sb.ToString();
            }
            var run = new List<Stroke>();
            foreach (char ch in s)
            {
                char lower = char.ToLowerInvariant(ch);
                if (lower >= 'a' && lower <= 'z') { run.Add(new Stroke(lower, ch != lower, false)); continue; }
                if (run.Count > 0) { sb.Append(Join(Compose(run))); run.Clear(); }
                sb.Append(ch);
            }
            if (run.Count > 0) sb.Append(Join(Compose(run)));
            return sb.ToString();
        }

        /// <summary>키 문자열(소문자)을 한글로 조합해서 보여줌 (dkssud → 안녕)</summary>
        public static string FromKeys(string keys)
        {
            var l = new List<Stroke>();
            foreach (char c in keys.ToLowerInvariant()) if (c >= 'a' && c <= 'z') l.Add(new Stroke(c, false, false));
            return Join(Compose(l));
        }

        public static List<Syllable> Compose(IList<Stroke> strokes)
        {
            var c = new Composer();
            foreach (var s in strokes) c.Add(ToJamo(s));
            c.Commit();
            return c.Output;
        }

        /// <summary>
        /// 화면에 보이는 그대로 조합: segs 는 서로 이어지지 않는 조각들의 시작 위치.
        /// (한글 상태에서 Backspace 로 확정된 글자가 생기면, 그 뒤에 치는 자모는 앞 글자와 합쳐지지 않음)
        /// </summary>
        public static List<Syllable> Compose(IList<Stroke> strokes, IList<int> segs)
        {
            if (segs == null || segs.Count <= 1) return Compose(strokes);
            var all = new List<Syllable>();
            for (int i = 0; i < segs.Count; i++)
            {
                int from = segs[i], to = i + 1 < segs.Count ? segs[i + 1] : strokes.Count;
                var part = new List<Stroke>();
                for (int j = from; j < to; j++) part.Add(strokes[j]);
                all.AddRange(Compose(part));
            }
            return all;
        }

        /// <summary>마지막 글자가 시작되는 키 위치 (rksk = 가나 → 2: "나"는 s,k 로 이루어짐)</summary>
        public static int LastSyllableStart(IList<Stroke> strokes)
        {
            List<Syllable> full = Compose(strokes);
            if (full.Count <= 1) return 0;
            var prefix = new List<Stroke>();
            int best = 0;
            for (int i = 1; i < strokes.Count; i++)
            {
                prefix.Add(strokes[i - 1]);
                List<Syllable> p = Compose(prefix);
                if (p.Count != full.Count - 1) continue;
                bool same = true;
                for (int j = 0; j < p.Count; j++) if (p[j].Text != full[j].Text) { same = false; break; }
                if (same) best = i;
            }
            return best;
        }

        /// <summary>KS X 1001 에는 없지만 채팅에서 흔히 쓰는 글자 (됬 같은 흔한 맞춤법 실수 포함)</summary>
        const string ExtraCommon = "됬됫햏뷁똠쀍꺆쨔뀨쀼잌앜핰킄낰헠쿸숰욬엌잇챱";

        public static bool IsCommonOrChat(char c) { return IsCommonSyllable(c) || ExtraCommon.IndexOf(c) >= 0; }

        sealed class Composer
        {
            public readonly List<Syllable> Output = new List<Syllable>();
            char cho, clus, jung, jong;   // '\0' = 없음. clus: 모음 없이 겹자음(ㄳ 등)일 때 두번째 자음

            public void Commit()
            {
                if (cho != '\0' && jung != '\0')
                {
                    int code = 0xAC00 + (Cho.IndexOf(cho) * 21 + Jung.IndexOf(jung)) * 28 + (jong == '\0' ? 0 : Jong.IndexOf(jong));
                    Output.Add(new Syllable { Text = ((char)code).ToString(), Complete = true });
                }
                else if (cho != '\0' && clus != '\0')
                    Output.Add(new Syllable { Text = ConsComb[cho.ToString() + clus].ToString(), Complete = false });
                else if (cho != '\0')
                    Output.Add(new Syllable { Text = cho.ToString(), Complete = false });
                else if (jung != '\0')
                    Output.Add(new Syllable { Text = jung.ToString(), Complete = false });
                cho = clus = jung = jong = '\0';
            }

            public void Add(char j)
            {
                if (IsVowel(j)) AddVowel(j); else AddConsonant(j);
            }

            void AddConsonant(char c)
            {
                if (cho != '\0' && jung == '\0' && clus == '\0')
                {
                    char comb;
                    if (ConsComb.TryGetValue(cho.ToString() + c, out comb)) { clus = c; return; }
                    Commit(); cho = c; return;
                }
                if (cho != '\0' && jung != '\0')
                {
                    if (jong == '\0')
                    {
                        if (Jong.IndexOf(c) > 0) { jong = c; return; }
                    }
                    else if (!ConsSplit.ContainsKey(jong))
                    {
                        char comb;
                        if (ConsComb.TryGetValue(jong.ToString() + c, out comb)) { jong = comb; return; }
                    }
                }
                Commit(); cho = c;
            }

            void AddVowel(char v)
            {
                char comb;
                if (cho == '\0' && jung == '\0') { jung = v; return; }
                if (cho != '\0' && clus != '\0')
                {
                    char second = clus; clus = '\0';
                    Commit(); cho = second; jung = v; return;
                }
                if (cho != '\0' && jung == '\0') { jung = v; return; }
                if (jong != '\0')
                {
                    string split;
                    char next;
                    if (ConsSplit.TryGetValue(jong, out split)) { jong = split[0]; next = split[1]; }
                    else { next = jong; jong = '\0'; }
                    Commit(); cho = next; jung = v; return;
                }
                // 모음만 있거나 초성+중성 상태
                if (VowelComb.TryGetValue(jung.ToString() + v, out comb)) { jung = comb; return; }
                Commit(); jung = v;
            }
        }
    }

    /// <summary>"창/입력칸을 옮겨도 한/영 유지" 판단 (테스트용으로 분리)</summary>
    public static class ModeRule
    {
        /// <summary>창을 옮긴 뒤 이 시간 동안은, 한/영 키를 누르지 않았는데 바뀐 한/영을 창이 스스로 되돌린 것으로 봄</summary>
        public const int SettleMs = 1500;

        /// <param name="moved">방금 다른 창·입력칸으로 옮겼음</param>
        /// <param name="settling">옮긴 지 SettleMs 가 안 지났음 (Windows 가 그 창의 한/영을 조금 늦게 되돌리는 경우가 있음)</param>
        /// <param name="userToggled">사용자가 한/영 키를 눌렀거나 이 프로그램이 변환하면서 바꿨음</param>
        public static bool ShouldRestore(bool keep, bool moved, bool settling, bool userToggled, int lastMode, int mode)
        {
            return keep && (moved || settling) && !userToggled && lastMode >= 0 && mode >= 0 && mode != lastMode;
        }

        /// <summary>
        /// 지금 상태를 '마지막으로 쓰던 한/영'으로 기억할지: 글자를 쳤거나 한/영을 바꾼 곳에서만 (처음 한 번은 그냥).
        /// 버튼·목록처럼 한/영 입력이 꺼진 곳은 늘 '영'으로 읽혀서, 거기 머물기만 해도 '영'을 기억하면 안 됨.
        /// </summary>
        public static bool ShouldLearn(int mode, bool typed, bool userToggled, int lastMode)
        {
            return mode >= 0 && (typed || userToggled || lastMode < 0);
        }
    }

    public enum ConvertKind { None, ToHangul, ToEnglish }

    public sealed class Decision
    {
        public ConvertKind Kind;
        public string Converted;       // 새로 입력할 글자
        public string Original;        // 화면에 있던 글자 (되돌리기용)
        public int DisplayedLength;    // 지워야 할 글자 수
        public string KeyString;       // 예외 목록용 키 문자열 (소문자)
        public bool Forced;            // "항상 바꿀 단어" 목록 때문에 바뀜
        public bool Mixed;             // 영어 단어 + 조사 (ai가) — 앞 단어 다시 검사는 안 함
        public bool SameMode;          // 바꾼 뒤에도 한/영 상태 그대로 (한글 상태에서 친 '먀가' → 'ai가' 처럼 계속 한글)
    }

    public sealed class Detector
    {
        public readonly HashSet<string> English;
        public readonly HashSet<string> Korean;
        public readonly HashSet<string> Ignore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);         // 영구 예외
        public readonly HashSet<string> SessionIgnore = new HashSet<string>(StringComparer.OrdinalIgnoreCase);  // 이번 실행 동안만
        public readonly HashSet<string> ForceHangul = new HashSet<string>(StringComparer.OrdinalIgnoreCase);    // 영문 상태에서 치면 항상 한글로 (키 문자열)
        public readonly HashSet<string> ForceEnglish = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // 한글 상태에서 치면 항상 영문으로 (키 문자열)

        const string LaughJamo = "ㅋㅎㅠㅜ";

        public Detector(IEnumerable<string> englishWords, IEnumerable<string> koreanWords)
        {
            English = new HashSet<string>(englishWords, StringComparer.OrdinalIgnoreCase);
            Korean = new HashSet<string>(koreanWords);
        }

        public static string EnglishText(IList<Stroke> keys)
        {
            var sb = new StringBuilder(keys.Count);
            foreach (var k in keys) sb.Append(k.EnglishChar);
            return sb.ToString();
        }

        static bool HasVowel(string w)
        {
            return w.IndexOfAny("aeiouy".ToCharArray()) >= 0;
        }

        /// <summary>두벌식으로 자음 키만(ㅋㅋ ㅎㅇ) 쳤거나 같은 모음만 반복(ㅠㅠ ㅜㅜ ㅡㅡ) — 한글 자모 놀이</summary>
        static bool OnlyOneJamoKind(string w)
        {
            bool vowel = false, same = true;
            for (int i = 0; i < w.Length; i++)
            {
                if ("yuiophjklbnm".IndexOf(w[i]) >= 0) vowel = true;
                if (i > 0 && w[i] != w[0]) same = false;
            }
            if (!vowel) return true;
            foreach (char c in w) if ("yuiophjklbnm".IndexOf(c) < 0) return false;
            return same;
        }

        static bool LooksEnglish(string w)
        {
            if (w.IndexOfAny("aeiou".ToCharArray()) < 0) return false;
            int cons = 0;
            for (int i = 0; i < w.Length; i++)
            {
                if ("aeiouy".IndexOf(w[i]) >= 0) cons = 0;
                else if (++cons >= 5) return false;
                if (i >= 2 && w[i] == w[i - 1] && w[i] == w[i - 2]) return false;
            }
            return true;
        }

        /// <summary>
        /// 한글 상태에서 ㄸ ㅉ ㅃ ㄲ ㅆ 를 치고 Shift 를 덜 뗀 채 ㅐ/ㅔ 를 쳐서 ㅒ/ㅖ 가 된 단어인지 (떄문, 뺴고, 썌, 쨰).
        /// 그 ㅒ/ㅖ 를 ㅐ/ㅔ 로 읽었을 때 멀쩡한 한글이면 한국어를 치다 생긴 오타 → 영어로 바꾸지 않음.
        /// (드문 글자 떄·썌 때문에 "깨진 한글 = 영어" 로 보거나, TO = to 처럼 영어 단어로 보던 문제)
        /// </summary>
        bool IsShiftSlipTypo(IList<Stroke> keys, IList<int> segs)
        {
            List<Stroke> fixedKeys = null;
            for (int i = 1; i < keys.Count; i++)
            {
                if (!Stroke.IsShiftSlip(keys[i - 1], keys[i].Key, keys[i].Shift)) continue;
                if (fixedKeys == null) fixedKeys = new List<Stroke>(keys);
                Stroke s = fixedKeys[i]; s.ShiftSlip = true; fixedKeys[i] = s;
            }
            if (fixedKeys == null) return false;
            List<Syllable> syl = segs != null ? Hangul.Compose(fixedKeys, segs) : Hangul.Compose(fixedKeys);
            if (Korean.Contains(Hangul.Join(syl))) return true;
            foreach (var s in syl)
                if (!s.Complete || !Hangul.IsCommonOrChat(s.Text[0])) return false;
            return true;
        }

        /// <summary>판단 민감도. 0: 신중(확실할 때만), 1: 보통, 2: 적극(애매해도 바꿈)</summary>
        public int Level = 1;

        /// <summary>
        /// 영어 단어 목록에 있거나, 목록에 있는 단어의 활용형인지 (girls, played, making, cities, stopped, faster, quickly).
        /// 단어 목록에는 기본형만 있어서, 활용형을 영문 상태로 치면 한글로 잘못 바뀌던 문제(girls → 햐긴)를 막음.
        /// </summary>
        public bool IsEnglishWord(string w)
        {
            if (English.Contains(w)) return true;
            int n = w.Length;
            if (n < 4) return false;
            foreach (string suf in new[] { "s", "es", "ed", "d", "ing", "er", "ers", "est", "ly", "ness", "ment", "ful", "less", "able" })
            {
                if (!w.EndsWith(suf, StringComparison.OrdinalIgnoreCase) || n - suf.Length < 3) continue;
                string stem = w.Substring(0, n - suf.Length);
                if (English.Contains(stem)) return true;
                if (suf != "s" && suf != "d" && English.Contains(stem + "e")) return true;                   // making → make, used → use
                if (stem.EndsWith("i", StringComparison.OrdinalIgnoreCase) && English.Contains(stem.Substring(0, stem.Length - 1) + "y")) return true;   // cities, tried, happily
                if (stem.Length >= 4 && stem[stem.Length - 1] == stem[stem.Length - 2] && English.Contains(stem.Substring(0, stem.Length - 1))) return true;   // stopped, running, bigger
            }
            return false;
        }

        bool IsValidKorean(List<Syllable> syl)
        {
            // 완성형 글자로만 이루어져야 함. 단, "안녕ㅋㅋ"처럼 끝에 붙은 ㅋ/ㅎ/ㅠ/ㅜ는 허용
            // — 같은 자모가 반복될 때만 (ㅋㅋ ㅎㅎ ㅠㅠ). ㅜㅎ 는 영어 -ng 를 친 것이라 웃음으로 안 봄 (airing → 먀갸ㅜㅎ)
            int end = syl.Count;
            while (end > 0 && !syl[end - 1].Complete && syl[end - 1].Text.Length == 1 && LaughJamo.IndexOf(syl[end - 1].Text[0]) >= 0
                   && syl[end - 1].Text == syl[syl.Count - 1].Text)
                end--;
            if (end == 0) return false;

            var sb = new StringBuilder();
            for (int i = 0; i < end; i++) sb.Append(syl[i].Text);
            string main = sb.ToString();
            if (Korean.Contains(main) && (Level > 0 || end >= 2)) return true;   // 사전에 있는 단어 (드문 글자 포함 가능)

            // 한 글자짜리는 오인이 잦아서(dot→앳, am→므) 보통은 한국어 단어 목록에 있을 때만, 신중은 아예 안 바꿈
            if (end == 1 && Level < 2) return false;
            // 드문 글자: 채팅에서 흔한 글자(됬 등)는 인정하고, 긴 단어는 4글자에 1개까지 봐 줌 (긴 단어일수록 드문 글자가 섞이기 쉬움)
            int rare = 0;
            for (int i = 0; i < end; i++)
            {
                if (!syl[i].Complete) return false;
                if (!Hangul.IsCommonOrChat(syl[i].Text[0])) rare++;
            }
            if (Level == 2) return true;                 // 적극: 드문 글자도 인정
            if (Level == 0) return rare == 0;            // 신중: 드문 글자가 있으면 안 바꿈
            return rare <= end / 4;
        }

        /// <summary>
        /// 앞 단어 다시 검사용: 바로 뒤 단어가 한글로 바뀌었으니 이 단어도 한글일 가능성이 높음 → 기준을 낮춰서 판단
        /// (rk dkssud → 가 안녕)
        /// </summary>
        public bool LooksKoreanInContext(IList<Stroke> keys)
        {
            if (keys.Count == 0) return false;
            foreach (var k in keys) if (k.Caps) return false;
            string lower = EnglishText(keys).ToLowerInvariant();
            if (Ignore.Contains(lower) || SessionIgnore.Contains(lower) || ForceEnglish.Contains(lower)) return false;
            List<Syllable> syl = Hangul.Compose(keys);
            foreach (var s in syl)
                if (!s.Complete || !Hangul.IsCommonSyllable(s.Text[0])) return false;
            // 영어 단어이기도 하면(so=내, go=해) 한국어 단어 목록에 있을 때만 — 뒤 단어가 한글이니 한국어일 가능성이 더 높음
            if (IsEnglishWord(lower)) return Korean.Contains(Hangul.Join(syl));
            return true;
        }

        /// <summary>앞 단어 다시 검사용: 바로 뒤 단어가 영어로 바뀌었으니 이 단어도 영어일 가능성이 높음</summary>
        public bool LooksEnglishInContext(IList<Stroke> keys)
        {
            if (keys.Count == 0) return false;
            foreach (var k in keys) if (k.Caps) return false;
            string lower = EnglishText(keys).ToLowerInvariant();
            if (Ignore.Contains(lower) || SessionIgnore.Contains(lower) || ForceHangul.Contains(lower)) return false;
            if (IsShiftSlipTypo(keys, null)) return false;
            List<Syllable> syl = Hangul.Compose(keys);
            if (IsEnglishWord(lower)) return true;    // 뒤 단어가 영어이니, 한국어 단어이기도 한 영어 단어(to=새, go=해)도 영어로
            if (Korean.Contains(Hangul.Join(syl))) return false;
            bool broken = false;
            foreach (var s in syl) if (!s.Complete) broken = true;
            return broken && HasVowel(lower) && LooksEnglish(lower);
        }

        /// <summary>판단 없이 반대 모드로 바꾼 결과 ("지금 바로 변환" 단축키용). 바꿀 수 없으면 null</summary>
        /// <param name="segs">한글 상태에서 화면에 보이는 글자 조각 (Backspace 로 생긴 확정 경계). 없으면 null</param>
        public Decision Flip(IList<Stroke> keys, bool hangulMode, IList<int> segs = null)
        {
            if (keys.Count == 0) return null;
            string eng = EnglishText(keys);
            List<Syllable> syl = hangulMode ? Hangul.Compose(keys, segs) : Hangul.Compose(keys);
            string han = Hangul.Join(syl);
            string lower = eng.ToLowerInvariant();
            if (!hangulMode)
                return new Decision { Kind = ConvertKind.ToHangul, Converted = han, Original = eng, DisplayedLength = keys.Count, KeyString = lower, Forced = true };
            foreach (var k in keys) if (k.Caps) return null;   // 한글 모드 + Caps Lock 이면 화면 글자를 알 수 없음
            return new Decision { Kind = ConvertKind.ToEnglish, Converted = eng, Original = han, DisplayedLength = syl.Count, KeyString = lower, Forced = true };
        }

        // 영어 단어 바로 뒤에 붙는 조사·서술격 조사 (ai가, pc에서, app을, api는, usb예요)
        // 참고: 조사 목록은 표준국어대사전의 격조사·보조사·접속조사 중 채팅에서 영어 낱말 뒤에 흔히 붙는 것만 골랐음.
        //   한영 자동 변환 오픈소스(inko, kortype, korean-utils 등)는 자판 변환만 하고 '영어 + 조사' 나눔은 없어서 직접 구현.
        static readonly HashSet<string> Josa = new HashSet<string>(new[] {
            "가", "이", "은", "는", "을", "를", "에", "의", "와", "과", "도", "로", "으로", "만", "에서", "에게", "한테", "께",
            "랑", "이랑", "까지", "부터", "처럼", "보다", "마다", "밖에", "조차", "이나", "나", "이든", "든", "이라도", "라도",
            "야", "이야", "요", "이요", "예요", "이에요", "인", "인데", "이고", "고", "이라", "라", "이라고", "라고", "이랑은",
            "이다", "다", "였다", "이었다", "에선", "에서는", "에는", "으로는", "로는", "한테는", "이는", "이가", "에요" });

        /// <summary>
        /// '영어 단어 + 조사' 로 나눠 볼 수 있으면 앞은 영어, 뒤는 한글로 바꾼 결과 (airk → ai가, 한글 상태의 먀가 → ai가). 아니면 null.
        /// 앞부분은 영어 단어 목록(또는 사용자가 예외로 둔 단어)에 있어야 하고, 한국어로도 말이 되는 경우(sork = 내가, tofh = 새로)는 한국어를 우선.
        /// </summary>
        Decision MixedJosa(IList<Stroke> keys, bool hangulMode, string eng, string lower, string han, int shown)
        {
            if (Korean.Contains(han) || Josa.Contains(han)) return null;   // 통째로 조사인 말(으로=dm+로, 에는, 보다)은 안 나눔
            int max = Math.Min(keys.Count - 2, 8);   // 영어는 2글자 이상
            for (int n = 1; n <= max; n++)
            {
                int split = keys.Count - n;
                var tailKeys = new List<Stroke>(n);
                for (int i = split; i < keys.Count; i++) tailKeys.Add(keys[i]);
                List<Syllable> tsyl = Hangul.Compose(tailKeys);
                bool complete = true;
                foreach (var s in tsyl) if (!s.Complete) complete = false;
                if (!complete) continue;
                string josa = Hangul.Join(tsyl);
                if (!Josa.Contains(josa)) continue;

                string p = lower.Substring(0, split);
                if (!IsEnglishWord(p) && !Ignore.Contains(p) && !SessionIgnore.Contains(p)) continue;
                var headKeys = new List<Stroke>(split);
                for (int i = 0; i < split; i++) headKeys.Add(keys[i]);
                if (Korean.Contains(Hangul.Join(Hangul.Compose(headKeys)))) continue;   // so=내, go=해, to=새 → 내가 · 해는 · 새로

                return new Decision
                {
                    Kind = ConvertKind.ToHangul, Converted = eng.Substring(0, split) + josa,
                    Original = hangulMode ? han : eng, DisplayedLength = shown, KeyString = lower,
                    Mixed = true, SameMode = hangulMode
                };
            }
            return null;
        }

        /// <param name="segs">한글 상태에서 화면에 보이는 글자 조각 (Backspace 로 생긴 확정 경계). 없으면 null</param>
        public Decision Decide(IList<Stroke> keys, bool hangulMode, IList<int> segs = null)
        {
            var none = new Decision { Kind = ConvertKind.None };
            if (keys.Count == 0) return none;
            foreach (var k in keys) if (k.Caps) return none;

            string eng = EnglishText(keys);
            string lower = eng.ToLowerInvariant();
            if (Ignore.Contains(lower) || SessionIgnore.Contains(lower)) return none;

            List<Syllable> syl = hangulMode ? Hangul.Compose(keys, segs) : Hangul.Compose(keys);
            string han = Hangul.Join(syl);

            // 사용자가 지정한 "항상 바꿀 단어"는 판단 규칙보다 우선
            if (!hangulMode && ForceHangul.Contains(lower))
                return new Decision { Kind = ConvertKind.ToHangul, Converted = han, Original = eng, DisplayedLength = keys.Count, KeyString = lower, Forced = true };
            if (hangulMode && ForceEnglish.Contains(lower))
                return new Decision { Kind = ConvertKind.ToEnglish, Converted = eng, Original = han, DisplayedLength = syl.Count, KeyString = lower, Forced = true };

            if (keys.Count < (Level == 0 ? 3 : 2)) return none;

            if (!hangulMode)
            {
                // 영문 상태에서 친 글자 -> 한글로 바꿀지
                // Shift 를 잘못 눌러도(QLdir) 쌍자음이 없는 키(L=ㅣ 등)는 한글이 똑같으므로 그대로 판단 → 삐약
                if (IsEnglishWord(lower)) return none;
                Decision mixed = MixedJosa(keys, false, eng, lower, han, keys.Count);
                if (mixed != null) return mixed;
                if (!IsValidKorean(syl)) return none;
                return new Decision
                {
                    Kind = ConvertKind.ToHangul, Converted = han, Original = eng,
                    DisplayedLength = keys.Count, KeyString = lower
                };
            }
            else
            {
                // 한글 상태에서 친 글자 -> 영문으로 바꿀지
                if (Korean.Contains(han)) return none;
                if (IsShiftSlipTypo(keys, segs)) return none;   // 떄문, 뺴고, 썌 처럼 Shift 를 덜 뗀 한국어 오타
                Decision mixed = MixedJosa(keys, true, eng, lower, han, syl.Count);
                if (mixed != null) return mixed;
                int invalid = 0, broken = 0;
                foreach (var s in syl)
                {
                    if (!s.Complete) broken++;
                    if (!s.Complete || !Hangul.IsCommonOrChat(s.Text[0])) invalid++;   // 됬 처럼 채팅에서 흔한 글자는 멀쩡한 한글로 봄
                }
                if (invalid == 0) return none;
                bool dict = IsEnglishWord(lower);
                // ㅋㅋ, ㅇㅇ, ㅠㅠ 같은 자음/모음 놀이 보호. 사전 단어는 한글 쪽에 자음과 모음이 섞여 있으면 허용 (html=ㅗ싀, thx=솥, btw=ㅠㅅㅈ)
                if (!HasVowel(lower) && (!dict || OnlyOneJamoKind(lower))) return none;

                // 깨진 글자가 많으면 영어로 봄: 신중은 사전 단어만, 보통은 4글자 이상·절반 이상, 적극은 3글자 이상·1/3 이상
                // 단, 완성된 글자 하나뿐이면(돍, 냬, 똠) 영어보다 한글 오타일 가능성이 높아서 사전 단어일 때만
                // 모든 글자가 완성된 한글이면(드문 글자가 섞여도) 사전 단어일 때만: 딮기 · 롤챔스 같은 신조어·줄임말을 영어로 바꾸지 않음 (딮기 → elvrl)
                bool oneSyllable = syl.Count == 1 && syl[0].Complete;
                bool garbage = oneSyllable || broken == 0 ? false
                             : Level == 1 ? keys.Count >= 4 && invalid * 2 >= syl.Count && LooksEnglish(lower)
                             : Level == 2 ? keys.Count >= 3 && invalid * 3 >= syl.Count && LooksEnglish(lower)
                             : false;
                if (!dict && !garbage) return none;
                return new Decision
                {
                    Kind = ConvertKind.ToEnglish, Converted = eng, Original = han,
                    DisplayedLength = syl.Count, KeyString = lower
                };
            }
        }
    }
}
