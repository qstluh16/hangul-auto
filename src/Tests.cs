// 핵심 로직 테스트 (콘솔용): build.bat test
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace HanEngAuto
{
    static class Tests
    {
        static int fail;

        static List<Stroke> K(string s)
        {
            var l = new List<Stroke>();
            foreach (char c in s) l.Add(new Stroke(char.ToLowerInvariant(c), char.IsUpper(c), false));
            return l;
        }

        static void Compose(string keys, string expect)
        {
            string got = Hangul.Join(Hangul.Compose(K(keys)));
            Check(got == expect, "compose " + keys + " -> " + got + " (기대: " + expect + ")");
        }

        static void Decide(Detector d, string keys, bool hangul, ConvertKind expect, string expectText)
        {
            var r = d.Decide(K(keys), hangul);
            bool ok = r.Kind == expect && (expect == ConvertKind.None || r.Converted == expectText);
            Check(ok, (hangul ? "[한] " : "[영] ") + keys + " -> " + r.Kind + (r.Converted != null ? " '" + r.Converted + "' del=" + r.DisplayedLength : ""));
        }

        static void Check(bool ok, string msg)
        {
            if (!ok) fail++;
            Console.WriteLine((ok ? "  ok   " : "  FAIL ") + msg);
        }

        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.WriteLine("== 조합 ==");
            Compose("dkssudgktpdy", "안녕하세요");
            Compose("rkatkgkqslek", "감사합니다");
            Compose("ghkdlxld", "화이팅");
            Compose("dkswdk", "앉아");
            Compose("rt", "ㄳ");
            Compose("rtk", "ㄱ사");
            Compose("Tkfkd", "사랑".Replace("사", "싸"));
            Compose("dhkd", "왕");
            Compose("ehfr", "돍");
            Compose("ehfrdl", "돍이");
            Compose("ehfrl", "돌기");
            Compose("hello", "ㅗ디ㅣㅐ");
            Compose("zzz", "ㅋㅋㅋ");
            Compose("rkqt", "값");
            Compose("rkqtdl", "값이");
            Compose("dmlwk", "의자");

            Console.WriteLine("== 2350자 판정 ==");
            Check(Hangul.IsCommonSyllable('가'), "가 = 일반");
            Check(!Hangul.IsCommonSyllable('똠'), "똠 = 비일반");
            Check(!Hangul.IsCommonSyllable('뷁'), "뷁 = 비일반");

            var d = new Detector(Words.English(), Words.Korean());
            Console.WriteLine("== 영문 상태 -> 한글 ==");
            Decide(d, "dkssudgktpdy", false, ConvertKind.ToHangul, "안녕하세요");
            Decide(d, "rkatkgkqslek", false, ConvertKind.ToHangul, "감사합니다");
            Decide(d, "dkssudzzz", false, ConvertKind.ToHangul, "안녕ㅋㅋㅋ");
            Decide(d, "skrk", false, ConvertKind.ToHangul, "나가");
            Decide(d, "Tkfkd", false, ConvertKind.ToHangul, "싸랑");
            Decide(d, "hello", false, ConvertKind.None, null);
            Decide(d, "the", false, ConvertKind.None, null);
            Decide(d, "go", false, ConvertKind.None, null);
            Decide(d, "and", false, ConvertKind.None, null);
            Decide(d, "when", false, ConvertKind.None, null);
            Decide(d, "work", false, ConvertKind.None, null);
            Decide(d, "Seoul", false, ConvertKind.None, null);
            Decide(d, "zzz", false, ConvertKind.None, null);
            Decide(d, "a", false, ConvertKind.None, null);

            Console.WriteLine("== 한글 상태 -> 영문 ==");
            Decide(d, "hello", true, ConvertKind.ToEnglish, "hello");
            Decide(d, "Hello", true, ConvertKind.ToEnglish, "Hello");
            Decide(d, "python", true, ConvertKind.ToEnglish, "python");
            Decide(d, "computer", true, ConvertKind.ToEnglish, "computer");
            Decide(d, "keyboard", true, ConvertKind.ToEnglish, "keyboard");
            Decide(d, "dkssud", true, ConvertKind.None, null);
            Decide(d, "zzz", true, ConvertKind.None, null);
            Decide(d, "bb", true, ConvertKind.None, null);
            Decide(d, "dd", true, ConvertKind.None, null);
            Decide(d, "dkssu", true, ConvertKind.None, null);   // 안녀 (정상)
            Decide(d, "dkssudd", true, ConvertKind.None, null); // 안녕ㅇ (오타)

            Console.WriteLine("== 한 글자 / 한국어 단어 목록 ==");
            Decide(d, "dk", false, ConvertKind.ToHangul, "아");         // 목록에 있는 한 글자
            Decide(d, "sp", false, ConvertKind.ToHangul, "네");
            Decide(d, "dot", false, ConvertKind.None, null);            // 앳: 목록에 없는 한 글자
            Decide(d, "rhkd", false, ConvertKind.ToHangul, "광");
            Decide(d, "EhadidRnd", false, ConvertKind.ToHangul, "똠양꿍"); // 드문 글자(똠)지만 목록에 있음
            Decide(d, "rmfotj", false, ConvertKind.ToHangul, "그래서");

            Console.WriteLine("== 영어 + 조사 (ai가) ==");
            Decide(d, "airk", false, ConvertKind.ToHangul, "ai가");      // 영문 상태: rk 만 '가' 로
            Decide(d, "airk", true, ConvertKind.ToHangul, "ai가");       // 한글 상태: 먀가 → ai가
            var mj = d.Decide(K("airk"), true);
            Check(mj.Mixed && mj.SameMode && mj.Original == "먀가" && mj.DisplayedLength == 2, "[한] airk SameMode/Original/del -> " + mj.SameMode + " " + mj.Original + " " + mj.DisplayedLength);
            var mj2 = d.Decide(K("airk"), false);
            Check(mj2.Mixed && !mj2.SameMode && mj2.Original == "airk" && mj2.DisplayedLength == 4, "[영] airk SameMode/Original/del -> " + mj2.SameMode + " " + mj2.Original + " " + mj2.DisplayedLength);
            Decide(d, "appdmfh", false, ConvertKind.ToHangul, "app으로");
            Decide(d, "pcdptj", false, ConvertKind.ToHangul, "pc에서");
            Decide(d, "apisms", true, ConvertKind.ToHangul, "api는");
            Decide(d, "apidms", true, ConvertKind.ToHangul, "api은");
            Decide(d, "sork", false, ConvertKind.ToHangul, "내가");        // 한국어 단어가 먼저
            Decide(d, "tofh", false, ConvertKind.ToHangul, "새로");
            Decide(d, "gosms", false, ConvertKind.ToHangul, "해는");
            Decide(d, "sork", true, ConvertKind.None, null);               // 한글 상태 내가: 그대로
            Decide(d, "dkdl", false, ConvertKind.ToHangul, "아이");        // 영어 아님 → 통째로
            Decide(d, "gndp", true, ConvertKind.None, null);               // 한글 상태 후에: gn+에 로 안 바꿈
            Decide(d, "dork", true, ConvertKind.None, null);               // 애가
            Decide(d, "didml", true, ConvertKind.None, null);              // 양의
            Decide(d, "thxdp", true, ConvertKind.None, null);              // 솥에
            Decide(d, "gndp", false, ConvertKind.ToHangul, "후에");        // 영문 상태로 친 후에 → 통째로 한글
            Decide(d, "do", true, ConvertKind.None, null);                 // 한 글자 애 는 그대로
            Decide(d, "dmfh", true, ConvertKind.None, null);               // 한글 상태 으로: dm+로 로 안 나눔
            Decide(d, "dmfh", false, ConvertKind.ToHangul, "으로");        // 영문 상태로 친 으로 → 통째로 한글
            Decide(d, "dmdmfh", true, ConvertKind.ToHangul, "dm으로");     // dm 뒤 조사는 그대로 됨
            int josaBad = 0;   // 조사 하나만 친 경우는 어떤 상태든 영어+조사로 나누면 안 됨
            foreach (string j in new[] { "으로", "에는", "보다", "마다", "에서", "으로는", "에선", "이랑", "부터", "까지", "처럼", "한테", "에게" })
                foreach (bool hm in new[] { true, false })
                {
                    var r = d.Decide(K(Hangul.ToKeys(j)), hm);
                    if (r.Mixed) { josaBad++; Console.WriteLine("  나뉨: " + j + " -> " + r.Converted); }
                }
            Check(josaBad == 0, "조사만 친 경우 나누지 않음 (나뉜 것 " + josaBad + "개)");

            Console.WriteLine("== 예외 단어 ==");
            d.Ignore.Add("skrk");
            Decide(d, "skrk", false, ConvertKind.None, null);
            d.SessionIgnore.Add("rkatk");
            Decide(d, "rkatk", false, ConvertKind.None, null);
            Check(Hangul.ToKeys("안녕") == "dkssud", "ToKeys 안녕 -> " + Hangul.ToKeys("안녕"));
            Check(Hangul.ToKeys("값이 왜") == "rkqtdldho", "ToKeys 값이 왜 -> " + Hangul.ToKeys("값이 왜"));
            Check(Hangul.ToKeys("Rock") == "rock", "ToKeys Rock -> " + Hangul.ToKeys("Rock"));
            Check(Hangul.FromKeys("dkssud") == "안녕", "FromKeys dkssud -> " + Hangul.FromKeys("dkssud"));
            // 입력 위치 표시가 끌려가듯 따라가기: 0초면 그대로, 한 번에 넘어가지 않음, 0.15초면 95% 넘게 도착, 프레임 간격과 무관
            Check(!ModeRule.ShouldLearn(0, false, false, 1), "한/영 유지: 버튼에 머물기만 하면 '영'을 기억하지 않음");
            Check(ModeRule.ShouldLearn(0, true, false, 1) && ModeRule.ShouldLearn(0, false, true, 1), "한/영 유지: 글자를 치거나 한/영을 바꾸면 기억");
            Check(ModeRule.ShouldLearn(1, false, false, -1) && !ModeRule.ShouldLearn(-1, true, true, 1), "한/영 유지: 처음엔 그냥 기억, 모르는 상태는 안 기억");
            Check(ForceWord.Target("dot") == "앳" && ForceWord.Target("Dot") == "앳", "항상 바꿀: dot 을 적으면 앳으로 바뀜");
            Check(ForceWord.Target("go") == "해" && ForceWord.Target("앳") == "dot", "항상 바꿀: go→해, 앳→dot");
            Check(ForceWord.Target("") == "" && ForceWord.Target("a1") == "", "항상 바꿀: 빈칸·숫자는 거절");
            Check(CaretMath.Refine(new Rectangle(488, 154, 1, 28), new Rectangle(489, 152, 1, 30)).X == 489, "Refine: 엇갈리면 큰 쪽 (UIA)");
            Check(CaretMath.Refine(new Rectangle(4653, 848, 1, 20), new Rectangle(4652, 847, 1, 21)).X == 4653, "Refine: 엇갈리면 큰 쪽 (MSAA)");
            Check(CaretMath.Refine(new Rectangle(488, 154, 1, 28), new Rectangle(600, 152, 1, 30)).X == 488, "Refine: 먼 UIA 값은 무시");
            Check(CaretMath.Refine(new Rectangle(488, 154, 1, 28), null).X == 488, "Refine: UIA 없으면 MSAA");
            Check(CaretMath.Ease(0, 100, 0, 0.045) == 0, "Ease dt=0 -> 안 움직임");
            float e1 = CaretMath.Ease(0, 100, 0.016, 0.045), e2 = CaretMath.Ease(CaretMath.Ease(0, 100, 0.008, 0.045), 100, 0.008, 0.045), e3 = CaretMath.Ease(0, 100, 0.15, 0.045);
            Check(e1 > 0 && e1 < 100 && Math.Abs(e1 - e2) < 0.01f && e3 > 95 && e3 < 100, "Ease " + e1 + " " + e2 + " " + e3);

            Console.WriteLine("== Shift 를 잘못 누른 경우 ==");
            Decide(d, "QLdir", false, ConvertKind.ToHangul, "삐약");    // L 에 Shift: ㅣ 는 그대로
            Decide(d, "DKssud", false, ConvertKind.ToHangul, "안녕");
            Decide(d, "Hello", false, ConvertKind.None, null);          // 대문자로 시작하는 영어 단어는 그대로
            Decide(d, "Then", false, ConvertKind.None, null);

            Console.WriteLine("== 지금 바로 변환 (판단 없이 반대로) ==");
            var f1 = d.Flip(K("ipad"), true);       // 한글 상태에서 치면 ㅑㅔㅁㅇ → 영어 목록에 없어도 ipad
            Check(f1 != null && f1.Converted == "ipad" && f1.DisplayedLength == 4, "Flip [한] ipad -> " + (f1 == null ? "null" : f1.Converted + " del=" + f1.DisplayedLength));
            var f2 = d.Flip(K("go"), false);        // 영문 상태 go → 해 (원래는 영어 단어라 안 바뀜)
            Check(f2 != null && f2.Converted == "해" && f2.DisplayedLength == 2, "Flip [영] go -> " + (f2 == null ? "null" : f2.Converted + " del=" + f2.DisplayedLength));
            var f3 = d.Flip(K("dkssud"), true);     // 한글 상태 안녕 → dkssud
            Check(f3 != null && f3.Converted == "dkssud" && f3.DisplayedLength == 2, "Flip [한] 안녕 -> " + (f3 == null ? "null" : f3.Converted + " del=" + f3.DisplayedLength));

            Console.WriteLine("== 판단 민감도 ==");
            var lv = new Detector(Words.English(), Words.Korean());
            lv.Level = 0;
            Decide(lv, "sp", false, ConvertKind.None, null);           // 신중: 한 글자는 안 바꿈
            Decide(lv, "dkssud", false, ConvertKind.ToHangul, "안녕");
            Decide(lv, "kotlinx", true, ConvertKind.None, null);        // 신중: 사전에 없으면 안 바꿈
            Decide(lv, "hello", true, ConvertKind.ToEnglish, "hello");
            lv.Level = 2;
            Decide(lv, "dot", false, ConvertKind.ToHangul, "앳");       // 적극: 목록에 없는 한 글자도
            Decide(lv, "zip", true, ConvertKind.ToEnglish, "zip");      // (사전 단어)
            Decide(lv, "kotlinx", true, ConvertKind.ToEnglish, "kotlinx");

            Console.WriteLine("== 앞 단어 다시 검사 ==");
            Console.WriteLine("== 영어 비속어·채팅 단어 (한글이 멀쩡하게 조합돼도 안 바꿈) ==");
            Decide(d, "fuck", false, ConvertKind.None, null);    // 려차
            Decide(d, "dick", false, ConvertKind.None, null);    // 야차
            Decide(d, "sucks", false, ConvertKind.None, null);   // 녀찬
            Decide(d, "gosh", false, ConvertKind.None, null);
            Decide(d, "rkwk", false, ConvertKind.ToHangul, "가자");

            Console.WriteLine("== 한글 상태: 쌍자음 뒤 Shift 를 덜 뗀 오타(떄 뺴 썌 쨰)는 영어로 안 바꿈 ==");
            Check(Hangul.Join(Hangul.Compose(K("EO"))) == "떄", "Shift 를 누른 채 E, O 는 떄");
            Decide(d, "EOans", true, ConvertKind.None, null);    // 떄문 (전에는 eoans 로 바뀜)
            Decide(d, "TO", true, ConvertKind.None, null);       // 썌 (전에는 영어 단어 to 로 바뀜)
            Decide(d, "QOrh", true, ConvertKind.None, null);     // 뺴고
            Decide(d, "WOfu", true, ConvertKind.None, null);     // 쨰려
            Decide(d, "ROsms", true, ConvertKind.None, null);    // 꺠는
            Decide(d, "TPdy", true, ConvertKind.None, null);     // 쎼요
            Check(!d.LooksEnglishInContext(K("TO")), "앞 단어 다시 검사도 썌 는 영어로 안 봄");
            Decide(d, "hello", true, ConvertKind.ToEnglish, "hello");   // 평소 영어는 그대로 바뀜
            Decide(d, "SO", true, ConvertKind.ToEnglish, "SO");         // 냬: ㄴ 은 쌍자음이 아니라 해당 없음 → 영어 so

            Console.WriteLine("== 영어 모음 없는 사전 단어 / 채팅 글자 / 한 글자 ==");
            Decide(d, "html", true, ConvertKind.ToEnglish, "html");   // ㅗ싀
            Decide(d, "btw", true, ConvertKind.ToEnglish, "btw");     // ㅠㅅㅈ
            Decide(d, "https", true, ConvertKind.ToEnglish, "https");
            Decide(d, "gg", true, ConvertKind.None, null);            // ㅎㅎ (자음 놀이)
            Decide(d, "bb", true, ConvertKind.None, null);            // ㅠㅠ
            Decide(d, "thx", true, ConvertKind.None, null);           // 솥 (멀쩡한 한글)
            Decide(d, "ehlT", true, ConvertKind.None, null);          // 됬 (채팅에서 흔한 글자)
            Decide(d, "ehfr", true, ConvertKind.None, null);          // 돍 (완성된 한 글자는 사전 단어만)
            Decide(d, "act", true, ConvertKind.ToEnglish, "act");     // ㅁㅊㅅ (a, e 는 두벌식 자음 키)

            Console.WriteLine("== 앞 단어 다시 검사 (계속) ==");
            Check(d.LooksKoreanInContext(K("rk")), "rk(가) 는 뒤 단어가 한글이면 한글");
            Check(d.LooksKoreanInContext(K("go")), "go(해) 는 한국어 단어이기도 해서 뒤 단어가 한글이면 한글 (go qhk → 해 봐)");
            Check(!d.LooksKoreanInContext(K("the")), "the 는 한국어 단어가 아니라 그대로");
            Check(d.LooksEnglishInContext(K("is")), "ㅑㄴ(is) 는 뒤 단어가 영어면 영어");
            Check(d.LooksEnglishInContext(K("to")), "새(to) 는 영어 단어이기도 해서 뒤 단어가 영어면 영어 (go to school)");
            Check(!d.LooksEnglishInContext(K("dkssud")), "안녕 은 그대로");

            Console.WriteLine("== 선택한 글 변환 ==");
            bool th;
            string c1 = Hangul.ConvertText("dkssudgktpdy, Rkrk 123!", out th);
            Check(c1 == "안녕하세요, 까가 123!" && th, "ConvertText 영→한: " + c1);
            string c2 = Hangul.ConvertText("ㅗ디ㅣㅐ 쑈ㅐ43", out th);
            Check(c2 == "hello Tyo43" && !th, "ConvertText 한→영: " + c2);

            Console.WriteLine("== 긴 단어 / 드문 글자 ==");
            Decide(d, "whgdmsgkfnehlTdjdy", false, ConvertKind.ToHangul, "좋은하루됬어요");          // 됬 (흔한 맞춤법 실수)
            Decide(d, "dlrjtdmsdkwnrlsrkfldjwkddmfdlfdmsrjtdlek", false, ConvertKind.ToHangul, "이것은아주긴가리어장을일은것이다");
            Check(Hangul.LastSyllableStart(K("rksk")) == 2, "LastSyllableStart rksk(가나) = 2");
            Check(Hangul.LastSyllableStart(K("dkss")) == 3, "LastSyllableStart dkss(안ㄴ) = 3");
            Check(Hangul.Join(Hangul.Compose(K("dksk"), new[] { 0, 3 })) == "안ㅏ", "조각 조합: 안 + ㅏ (Backspace 뒤 확정된 글자는 안 합쳐짐)");
            var fs = d.Flip(K("dksk"), true, new[] { 0, 3 });
            Check(fs != null && fs.DisplayedLength == 2, "조각이 있으면 지울 글자 수도 화면 기준 (2글자)");

            Console.WriteLine("== 항상 바꿀 단어 ==");
            Decide(d, "go", false, ConvertKind.None, null);         // 원래는 영어 단어라 안 바뀜
            d.ForceHangul.Add("go");
            Decide(d, "go", false, ConvertKind.ToHangul, "해");    // '해' 를 넣으면 바뀜
            Decide(d, "go", true, ConvertKind.None, null);          // 한글 상태 '해' 는 그대로
            Decide(d, "dot", true, ConvertKind.None, null);         // 앳: 정상 글자라 원래는 안 바뀜
            d.ForceEnglish.Add("dot");
            Decide(d, "dot", true, ConvertKind.ToEnglish, "dot");  // 'dot' 을 넣으면 바뀜
            d.Ignore.Add("dot");
            Decide(d, "dot", true, ConvertKind.None, null);         // 예외가 우선

            Console.WriteLine("== 영어 활용형 (girls → 햐긴 이던 문제) ==");
            foreach (int lvl in new[] { 0, 1, 2 })
            {
                var dl = new Detector(Words.English(), Words.Korean()); dl.Level = lvl;
                foreach (string w in new[] { "girls", "Girls", "boys", "games", "played", "playing", "making", "cities", "stopped", "running", "airing", "streaming", "faster", "quickly" })
                    Decide(dl, w, false, ConvertKind.None, null);
                Decide(dl, "dkssudgktpdy", false, ConvertKind.ToHangul, "안녕하세요");   // 한국어는 그대로 바뀜
                Decide(dl, "dkssudzz", false, ConvertKind.ToHangul, "안녕ㅋㅋ");        // 같은 자모 반복은 웃음
                Decide(dl, "elvrl", true, ConvertKind.None, null);                       // 딮기 → elvrl 이던 문제
                Decide(dl, "fhfcotm", true, ConvertKind.None, null);                     // 롤챔스
                Decide(dl, "elvmffjtmrldk", true, ConvertKind.None, null);               // 디플러스기아
            }
            Decide(d, "elvrl", false, ConvertKind.ToHangul, "딮기");     // 영문 상태로 잘못 친 딮기는 바로잡음 (단어장)
            Decide(d, "dplus", false, ConvertKind.None, null);          // 영문 표기는 영어로 둠
            Decide(d, "Dplus", false, ConvertKind.None, null);
            Decide(d, "KIA", false, ConvertKind.None, null);
            Decide(d, "faker", true, ConvertKind.ToEnglish, "faker");   // 한글 상태로 친 선수 이름 → 영어
            Check(d.IsEnglishWord("girls") && d.IsEnglishWord("cities") && !d.IsEnglishWord("elvrl") && !d.IsEnglishWord("gksms"), "IsEnglishWord 활용형");

            Console.WriteLine("== 창/입력칸을 옮겨도 한/영 유지 ==");
            Check(ModeRule.ShouldRestore(true, true, true, false, 1, 0), "다른 창으로 옮겼더니 영문 → 한글로 맞춤");
            Check(ModeRule.ShouldRestore(true, false, true, false, 1, 0), "옮긴 직후 창이 스스로 영문으로 되돌림 → 다시 한글로 (이전에는 이걸 사용자가 바꾼 걸로 기억)");
            Check(!ModeRule.ShouldRestore(true, false, false, false, 1, 0), "옮긴 지 오래 지나 같은 칸에서 바뀐 건 그대로 둠");
            Check(!ModeRule.ShouldRestore(true, false, true, true, 1, 0), "사용자가 한/영 키로 바꾸면 그대로 둠");
            Check(!ModeRule.ShouldRestore(true, true, true, false, 1, -1), "한/영을 알 수 없는 창(UWP 등)은 건드리지 않음");
            Check(!ModeRule.ShouldRestore(false, true, true, false, 1, 0), "설정이 꺼져 있으면 안 맞춤");

            Console.WriteLine("== 커뮤니티 단어장 검사 ==");
            int clash = 0;
            var enOnly = new HashSet<string>(Words.English(), StringComparer.OrdinalIgnoreCase);
            foreach (string w in Words.Community(true))
            {
                bool tt; string keys = Hangul.ConvertText(w, out tt).ToLowerInvariant();
                if (enOnly.Contains(keys)) { clash++; Console.WriteLine("  영어 단어와 겹침: " + w + " = " + keys); }
            }
            Check(clash == 0, "단어장 표기의 자판 키가 영어 단어와 겹치지 않음 (" + Words.Community(true).Count + "개)");

            Console.WriteLine("== 사전 단어 수 ==");
            Console.WriteLine("  영어 " + Words.English().Length + "개, 한국어 " + Words.Korean().Length + "개");

            Console.WriteLine(fail == 0 ? "\n모든 테스트 통과" : "\n실패: " + fail);
            return fail == 0 ? 0 : 1;
        }
    }
}
