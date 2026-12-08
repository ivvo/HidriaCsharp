using System.Globalization;
using System.Security;
using System.Text;
using AuroraVisionGenerator.Core.Model;
using static AuroraVisionGenerator.Core.Generation.Plc.PlcLayout;

namespace AuroraVisionGenerator.Core.Generation.Plc;

/// <summary>
/// Zaslon »Strojni vid« za KTP700 Basic (800×480, WinCC Basic/Comfort V20) v formatu TIA Openness za uvoz s TIA_ToolKit
/// (Screens\&lt;ime&gt;.xml). Prenos skripte Tia_AuroraVision\Uvoz\HMI_zaslon_StrojniVid.ps1, preizkušene 8. 12. 2026
/// (prevod brez napak, predloga Template_1), posplošen na N postaj × R rezultatov: en zaslon na postajo.
/// Tagi so HMI tagi, ki jih TIA ustvari, ko DB-je VISION_StationK_HMI in VISION_System povlečeš v HMI tabelo tagov
/// (ime = &lt;DB&gt;_&lt;člen&gt;). HMI polja so od 0: PLC Result[1] = HMI …_Result[0].
/// Predloga mora imeti notranji tag za številko zaslona (privzeto Tag_ScreenNumber, UInt).
/// </summary>
public static class HmiScreenGenerator
{
    /// <summary>Največ rezultatov, ki jih pokaže kartica »Zadnji rezultat« (ostali so v Aurori / na PLC).</summary>
    public const int MaxShownResults = 4;
    public const string DefaultTemplate = "Template_1";
    public const string DefaultScreenNumberTag = "Tag_ScreenNumber";
    public const string HmiFolder = "HMI_KTP700";

    public static string ScreenName(int k) => $"Vision_{Id(k)}";
    public static int ScreenNumber(int k) => 100 + k;
    /// <summary>Pot v mapi PLC generiranega projekta (enaka struktura kot izvoz TIA_ToolKit: &lt;naprava&gt;\Screens\&lt;ime&gt;.xml).</summary>
    public static string RelativePath(int k) => Path.Combine(HmiFolder, "Screens", ScreenName(k) + ".xml");

    // barve (Hidria HMI Standard 2.0)
    private const string Blue = "29, 83, 131", Dark = "4, 62, 135", Grey = "240, 240, 240", Card = "255, 255, 255", Line = "138, 161, 193";
    private const string Txt = "30, 40, 60", Green = "0, 150, 70", LedOff = "200, 200, 200", Red = "220, 50, 50", Yellow = "213, 192, 21";
    private const string Hint = "110, 120, 140", White = "255, 255, 255";

    public static string Generate(VisionProject m, int k, string template = DefaultTemplate, string screenNumberTag = DefaultScreenNumberTag)
        => new Builder().Screen(m, k, template, screenNumberTag);

    private sealed class Builder
    {
        private int _id = 0x20;
        private string NewId() => (++_id).ToString("X", CultureInfo.InvariantCulture);
        private static string Esc(string s) => SecurityElement.Escape(s) ?? "";

        private string Font(int size, string style) =>
            $"<Hmi.Globalization.MultiLingualFont ID=\"{NewId()}\" CompositionName=\"Font\"><ObjectList><Hmi.Globalization.FontItem ID=\"{NewId()}\" CompositionName=\"Items\"><AttributeList><Culture>en-US</Culture><FontFamily>Tahoma</FontFamily><FontSize>{size}</FontSize><FontStyle>{style}</FontStyle></AttributeList></Hmi.Globalization.FontItem></ObjectList></Hmi.Globalization.MultiLingualFont>";

        private string MText(string comp, string text)
        {
            var a = NewId(); var b = NewId();
            var t = text.Length > 0 ? $"<Text><body><p>{Esc(text)}</p></body></Text>" : "<Text />";
            return $"<MultilingualText ID=\"{a}\" CompositionName=\"{comp}\"><ObjectList><MultilingualTextItem ID=\"{b}\" CompositionName=\"Items\"><AttributeList><Culture>en-US</Culture>{t}</AttributeList></MultilingualTextItem></ObjectList></MultilingualText>";
        }

        private string Rect(string name, int l, int t, int w, int h, string back, string border, int bw) =>
            $"<Hmi.Screen.Rectangle ID=\"{NewId()}\" CompositionName=\"ScreenItems\"><AttributeList><BackColor>{back}</BackColor><BackFillStyle>Solid</BackFillStyle><BorderColor>{border}</BorderColor><BorderWidth>{bw}</BorderWidth><EdgeStyle>Solid</EdgeStyle><Flashing>None</Flashing><Height>{h}</Height><Left>{l}</Left><ObjectName>{name}</ObjectName><RoundCornerHeight>0</RoundCornerHeight><RoundCornerWidth>0</RoundCornerWidth><TabIndex>-1</TabIndex><Top>{t}</Top><UseDesignColorSchema>false</UseDesignColorSchema><Width>{w}</Width></AttributeList></Hmi.Screen.Rectangle>";

        private string Text(string name, int l, int t, int w, int h, string text, string fore, int size, string style, string align = "Left")
        {
            var i = NewId();
            return $"<Hmi.Screen.TextField ID=\"{i}\" CompositionName=\"ScreenItems\"><AttributeList><BackColor>255, 255, 255</BackColor><BackFillStyle>Transparent</BackFillStyle><BorderBackColor>101, 103, 115</BorderBackColor><BorderColor>71, 73, 87</BorderColor><BorderWidth>0</BorderWidth><BottomMargin>0</BottomMargin><CornerRadius>0</CornerRadius><EdgeStyle>Solid</EdgeStyle><FitToLargest>false</FitToLargest><Flashing>None</Flashing><ForeColor>{fore}</ForeColor><Height>{h}</Height><HorizontalAlignment>{align}</HorizontalAlignment><Left>{l}</Left><LeftMargin>2</LeftMargin><ObjectName>{name}</ObjectName><RightMargin>2</RightMargin><TabIndex>-1</TabIndex><TextOrientation>Horizontal</TextOrientation><Top>{t}</Top><TopMargin>0</TopMargin><UseDesignColorSchema>false</UseDesignColorSchema><VerticalAlignment>Middle</VerticalAlignment><Width>{w}</Width></AttributeList><ObjectList>{Font(size, style)}{MText("Text", text)}</ObjectList></Hmi.Screen.TextField>";
        }

        private static string TagLink(string elem, string tag) => $"<LinkList><{elem} TargetID=\"@OpenLink\"><Name>{Esc(tag)}</Name></{elem}></LinkList>";

        private string IO(string name, int l, int t, int w, string tag, string mode, string format, int len, string pattern, int tab, int h = 30)
        {
            var i = NewId(); var p = NewId(); var d = NewId();
            var pat = pattern.Length > 0 ? $"<FormatPattern>{pattern}</FormatPattern>" : "";
            var back = mode == "Output" ? "232, 238, 246" : "255, 255, 255";
            return $"<Hmi.Screen.IOField ID=\"{i}\" CompositionName=\"ScreenItems\"><AttributeList><AboveUpperLimitColor>237, 88, 97</AboveUpperLimitColor><BackColor>{back}</BackColor><BackFillStyle>Solid</BackFillStyle><BelowLowerLimitColor>241, 161, 44</BelowLowerLimitColor><BorderBackColor>{Line}</BorderBackColor><BorderColor>{Line}</BorderColor><BorderWidth>1</BorderWidth><BottomMargin>2</BottomMargin><CornerRadius>0</CornerRadius><DataFormat>{format}</DataFormat><EdgeStyle>Solid</EdgeStyle><Enabled>true</Enabled><FieldLength>{len}</FieldLength><FitToLargest>false</FitToLargest><Flashing>None</Flashing><ForeColor>{Txt}</ForeColor>{pat}<Height>{h}</Height><HiddenInput>false</HiddenInput><HorizontalAlignment>Right</HorizontalAlignment><Left>{l}</Left><LeftMargin>3</LeftMargin><Mode>{mode}</Mode><ObjectName>{name}</ObjectName><RightMargin>4</RightMargin><ShiftDecimalPoint>0</ShiftDecimalPoint><ShowLeadingZeros>false</ShowLeadingZeros><TabIndex>{tab}</TabIndex><TextOrientation>Horizontal</TextOrientation><Top>{t}</Top><TopMargin>2</TopMargin><Unit /><UseDesignColorSchema>false</UseDesignColorSchema><UseTwoHandOperation>false</UseTwoHandOperation><VerticalAlignment>Middle</VerticalAlignment><Width>{w}</Width></AttributeList><ObjectList>{Font(15, "Bold")}{MText("HelpText", "")}<Hmi.Screen.Property ID=\"{p}\" CompositionName=\"Properties\"><AttributeList><Name>ProcessValue</Name></AttributeList><ObjectList><Hmi.Dynamic.TagConnectionDynamic ID=\"{d}\" CompositionName=\"Dynamic\"><AttributeList><Indirect>false</Indirect></AttributeList>{TagLink("Tag", tag)}</Hmi.Dynamic.TagConnectionDynamic></ObjectList></Hmi.Screen.Property></ObjectList></Hmi.Screen.IOField>";
        }

        private string Led(string name, int l, int t, string tag, string onColor)
        {
            var i = NewId(); var an = NewId(); var tr = NewId(); var r1 = NewId(); var r0 = NewId();
            return $"<Hmi.Screen.Circle ID=\"{i}\" CompositionName=\"ScreenItems\"><AttributeList><BackColor>{LedOff}</BackColor><BackFillStyle>Solid</BackFillStyle><BorderColor>110, 110, 110</BorderColor><BorderWidth>1</BorderWidth><EdgeStyle>Solid</EdgeStyle><Flashing>None</Flashing><Height>20</Height><Left>{l}</Left><ObjectName>{name}</ObjectName><Radius>10</Radius><TabIndex>-1</TabIndex><Top>{t}</Top><UseDesignColorSchema>false</UseDesignColorSchema><Width>20</Width></AttributeList><ObjectList><Hmi.Dynamic.RangeAppearanceAnimation ID=\"{an}\" CompositionName=\"Animations\"><AttributeList><Name>RangeAppearanceAnimation</Name></AttributeList><ObjectList><Hmi.Dynamic.TagElementTrigger ID=\"{tr}\" CompositionName=\"RangeTag\">{TagLink("Tag", tag)}</Hmi.Dynamic.TagElementTrigger><Hmi.Dynamic.Range ID=\"{r1}\" CompositionName=\"RangeValues\"><AttributeList><BackColor>{onColor}</BackColor><FlashingType>No</FlashingType><ForeColor>24, 28, 49</ForeColor><LowerLimit>1</LowerLimit><UpperLimit>1</UpperLimit></AttributeList></Hmi.Dynamic.Range><Hmi.Dynamic.Range ID=\"{r0}\" CompositionName=\"RangeValues\"><AttributeList><BackColor>{LedOff}</BackColor><FlashingType>No</FlashingType><ForeColor>24, 28, 49</ForeColor><LowerLimit>0</LowerLimit><UpperLimit>0</UpperLimit></AttributeList></Hmi.Dynamic.Range></ObjectList></Hmi.Dynamic.RangeAppearanceAnimation></ObjectList></Hmi.Screen.Circle>";
        }

        /// <summary>Dogodek z eno sistemsko funkcijo. Parameter "Tag" = povezava na tag, ostali = številska vrednost.</summary>
        private string Ev(string evt, string func, params (string Name, string Value)[] pars)
        {
            var e = NewId(); var h = NewId(); var f = NewId();
            var ps = new StringBuilder();
            foreach (var (n, v) in pars)
            {
                var pid = NewId();
                ps.Append(n == "Tag"
                    ? $"<Hmi.Event.FunctionListEntryParameter ID=\"{pid}\" CompositionName=\"Parameters\"><AttributeList><Name>Tag</Name></AttributeList>{TagLink("Value", v)}</Hmi.Event.FunctionListEntryParameter>"
                    : $"<Hmi.Event.FunctionListEntryParameter ID=\"{pid}\" CompositionName=\"Parameters\"><AttributeList><Name>{n}</Name><Value Type=\"System.Double\">{v}</Value></AttributeList></Hmi.Event.FunctionListEntryParameter>");
            }
            return $"<Hmi.Event.Event ID=\"{e}\" CompositionName=\"Events\"><AttributeList><Name>{evt}</Name></AttributeList><ObjectList><Hmi.Event.FunctionListEventHandler ID=\"{h}\" CompositionName=\"EventHandler\"><ObjectList><Hmi.Event.FunctionListEntry ID=\"{f}\" CompositionName=\"FunctionListEntries\"><AttributeList><Name>{func}</Name><Type>SystemFunction</Type></AttributeList><ObjectList>{ps}</ObjectList></Hmi.Event.FunctionListEntry></ObjectList></Hmi.Event.FunctionListEventHandler></ObjectList></Hmi.Event.Event>";
        }

        private string Btn(string name, int l, int t, int w, int h, string text, string back, string events, int tab)
        {
            var i = NewId();
            return $"<Hmi.Screen.Button ID=\"{i}\" CompositionName=\"ScreenItems\"><AttributeList><BackColor>{back}</BackColor><BackFillStyle>Solid</BackFillStyle><BitNumber>0</BitNumber><BorderBackColor>{back}</BorderBackColor><BorderColor>{Dark}</BorderColor><BorderWidth>1</BorderWidth><CornerRadius>3</CornerRadius><CornerStyle>Pointed</CornerStyle><EdgeStyle>Solid</EdgeStyle><Enabled>true</Enabled><FitToLargest>false</FitToLargest><Flashing>None</Flashing><FocusColor>148, 182, 231</FocusColor><FocusWidth>2</FocusWidth><ForeColor>255, 255, 255</ForeColor><Height>{h}</Height><HorizontalAlignment>Center</HorizontalAlignment><HorizontalPictureAlignment>Center</HorizontalPictureAlignment><HotKey>0</HotKey><Left>{l}</Left><Mode>Text</Mode><ObjectName>{name}</ObjectName><PictureAreaBottomMargin>0</PictureAreaBottomMargin><PictureAreaLeftMargin>0</PictureAreaLeftMargin><PictureAreaRightMargin>0</PictureAreaRightMargin><PictureAreaTopMargin>0</PictureAreaTopMargin><PictureAutoSizing>StretchPicture</PictureAutoSizing><TabIndex>{tab}</TabIndex><TextAreaBottomMargin>0</TextAreaBottomMargin><TextAreaLeftMargin>0</TextAreaLeftMargin><TextAreaRightMargin>0</TextAreaRightMargin><TextAreaTopMargin>0</TextAreaTopMargin><TextOrientation>Horizontal</TextOrientation><Top>{t}</Top><UseDesignColorSchema>false</UseDesignColorSchema><UseTwoHandOperation>false</UseTwoHandOperation><VerticalAlignment>Middle</VerticalAlignment><VerticalPictureAlignment>Middle</VerticalPictureAlignment><Width>{w}</Width></AttributeList><ObjectList>{events}{Font(16, "Bold")}{MText("HelpText", "")}{MText("TextOff", text)}{MText("TextOn", text)}</ObjectList></Hmi.Screen.Button>";
        }

        private string CardBox(string key, int l, int t, int w, int h, string title) =>
            Rect($"Card_{key}", l, t, w, h, Card, Line, 1) + Rect($"CardHead_{key}", l, t, w, 24, Blue, Blue, 0) + Text($"CardTitle_{key}", l + 6, t, w - 12, 24, title, White, 14, "Bold");

        public string Screen(VisionProject m, int k, string template, string screenNumberTag)
        {
            var s = m.Stations[k - 1];
            var hmi = HmiDbName(k);
            var sys = SystemDbName;
            var station = string.IsNullOrWhiteSpace(s.DisplayName) ? Id(k) : s.DisplayName.Trim();
            var items = new List<string>();

            // 1) Stanje (levo)
            items.Add(CardBox("State", 6, 56, 252, 366, Clip($"Stanje: {station}", 28)));
            var leds = new (string Key, string Tag, string Text, string On)[]
            {
                ("Alive", $"{sys}_Alive", "Strojni vid teče", Green),
                ("Ready", $"{hmi}_Ready", "Pripravljen", Green),
                ("RecipeOk", $"{hmi}_RecipeOk", "Recept potrjen", Green),
                ("Busy", $"{hmi}_Busy", "Zajem poteka", Yellow),
                ("PartOk", $"{hmi}_PartOk", "Zadnji kos OK", Green),
                ("PartBad", $"{hmi}_PartBad", "Zadnji kos NOK", Red),
                ("Error", $"{hmi}_Error", "Napaka strojnega vida", Red),
                ("Timeout", $"{hmi}_Timeout", "Ni odgovora (timeout)", Red),
                ("CommError", $"{sys}_CommError", "Napaka komunikacije", Red),
                ("AllReady", $"{sys}_AllReady", m.Stations.Count > 1 ? "Vse postaje pripravljene" : "Vse pripravljeno", Green),
            };
            var y = 90;
            foreach (var d in leds)
            {
                items.Add(Led($"Led_{d.Key}", 18, y + 3, d.Tag, d.On));
                items.Add(Text($"LedText_{d.Key}", 46, y, 206, 26, d.Text, Txt, 14, "Regular"));
                y += 32;
            }

            // 2) Recept in ukazi (sredina)
            items.Add(CardBox("Cmd", 266, 56, 262, 270, "Recept in ukazi"));
            items.Add(Text("Lbl_Type", 276, 90, 110, 30, "Tip (Type):", Txt, 14, "Regular"));
            items.Add(IO("IO_TypeSel", 400, 90, 116, $"{hmi}_TypeSel", "InOutput", "Decimal", 3, "999", 1));
            items.Add(Text("Lbl_Program", 276, 128, 110, 30, "Program:", Txt, 14, "Regular"));
            items.Add(IO("IO_ProgramSel", 400, 128, 116, $"{hmi}_ProgramSel", "InOutput", "Decimal", 3, "999", 2));
            items.Add(Btn("Btn_Start", 276, 172, 240, 58, "START", Green, Ev("Press", "SetBit", ("Tag", $"{hmi}_Start")) + Ev("Release", "ResetBit", ("Tag", $"{hmi}_Start")), 3));
            items.Add(Btn("Btn_Reset", 276, 238, 116, 44, "Reset", Line, Ev("Press", "SetBit", ("Tag", $"{hmi}_ResetReq")) + Ev("Release", "ResetBit", ("Tag", $"{hmi}_ResetReq")), 4));
            items.Add(Text("Lbl_ReqNo", 400, 236, 116, 20, "Zadnja zahteva", Txt, 12, "Regular", "Center"));
            items.Add(IO("IO_ReqNo", 400, 256, 116, $"{hmi}_ReqNo", "Output", "Decimal", 3, "999", -1));
            items.Add(Text("Hint_Cmd", 276, 290, 240, 30, "Start: recept potrjen + pripravljen", Hint, 11, "Italic"));

            // 3) Zadnji rezultat (desno): do 2 rezultata postavitev kot v preizkušenem zaslonu, 3–4 strnjeno
            var r = s.Results.Count;
            var n = Math.Min(r, MaxShownResults);
            items.Add(CardBox("Res", 536, 56, 258, 270, r > n ? $"Zadnji rezultat (1–{n} od {r})" : "Zadnji rezultat"));
            var compact = n > 2;
            int rowTop = compact ? 88 : 90, step = compact ? 30 : 38, rowH = compact ? 28 : 30;
            for (var i = 0; i < n; i++)
            {
                var res = s.Results[i];
                var label = string.IsNullOrWhiteSpace(res.Name) ? $"Rezultat {i + 1}" : res.Name.Trim();
                if (!string.IsNullOrWhiteSpace(res.Unit)) label += $" [{res.Unit.Trim()}]";
                var pattern = Pattern(res.Decimals);
                items.Add(Text($"Lbl_Res{i + 1}", 546, rowTop + i * step, 110, rowH, Clip(label, 16) + ":", Txt, compact ? 12 : 14, "Regular"));
                items.Add(IO($"IO_Res{i + 1}", 660, rowTop + i * step, 124, $"{hmi}_Result[{i}]", "Output", "Decimal", pattern.Length, pattern, -1, rowH));
            }
            int sep = compact ? rowTop + n * step + 2 : 168;
            int okTop = compact ? sep + 4 : 178, nokTop = compact ? sep + 38 : 216, btnTop = compact ? sep + 74 : 262, btnH = compact ? 36 : 44;
            items.Add(Rect("Sep_Res", 546, sep, 238, 1, Line, Line, 0));
            items.Add(Text("Lbl_Ok", 546, okTop, 110, 30, "Kosov OK:", Green, 14, "Bold"));
            items.Add(IO("IO_CountOk", 660, okTop, 124, $"{hmi}_CountOk", "Output", "Decimal", 8, "99999999", -1));
            items.Add(Text("Lbl_Nok", 546, nokTop, 110, 30, "Kosov NOK:", Red, 14, "Bold"));
            items.Add(IO("IO_CountNok", 660, nokTop, 124, $"{hmi}_CountNok", "Output", "Decimal", 8, "99999999", -1));
            items.Add(Btn("Btn_ResetCounters", 546, btnTop, 238, btnH, "Ponastavi števca", Line,
                Ev("Press", "SetTag", ("Tag", $"{hmi}_CountOk"), ("Value", "0")) + Ev("Release", "SetTag", ("Tag", $"{hmi}_CountNok"), ("Value", "0")), 5));

            // 4) DMC (spodaj)
            items.Add(CardBox("Dmc", 266, 334, 528, 88, "DMC / serijska koda za strojni vid"));
            items.Add(IO("IO_Dmc", 276, 368, 384, $"{hmi}_DmcText", "InOutput", "String", DmcLength, new string('?', DmcLength), 6));
            items.Add(Btn("Btn_SendDmc", 668, 366, 116, 44, "Pošlji DMC", Blue, Ev("Press", "SetBit", ("Tag", $"{hmi}_DmcSet")), 7));

            // zaslon: GenerateScreen zapiše številko zaslona v tag predloge (označitev v navigaciji)
            var number = ScreenNumber(k);
            var genEv = Ev("GenerateScreen", "SetTag", ("Tag", screenNumberTag), ("Value", number.ToString(CultureInfo.InvariantCulture)));
            var help = MText("HelpText", "");
            var layer = NewId();
            var sb = new StringBuilder();
            sb.Append(Header);
            sb.Append("  <Hmi.Screen.Screen ID=\"0\">\r\n    <AttributeList>\r\n      <ActiveLayer>0</ActiveLayer>\r\n");
            sb.Append($"      <BackColor>{Grey}</BackColor>\r\n      <GridColor>0, 0, 0</GridColor>\r\n      <Height>480</Height>\r\n");
            sb.Append($"      <Name>{Esc(ScreenName(k))}</Name>\r\n      <Number>{number}</Number>\r\n      <Visible>true</Visible>\r\n      <Width>800</Width>\r\n    </AttributeList>\r\n");
            sb.Append($"    <LinkList>\r\n      <Template TargetID=\"@OpenLink\">\r\n        <Name>{Esc(template)}</Name>\r\n      </Template>\r\n    </LinkList>\r\n");
            sb.Append($"    <ObjectList>\r\n      {genEv}\r\n      {help}\r\n");
            sb.Append($"      <Hmi.Screen.ScreenLayer ID=\"{layer}\" CompositionName=\"Layers\">\r\n        <AttributeList>\r\n          <Index>0</Index>\r\n          <Name />\r\n          <VisibleES>true</VisibleES>\r\n        </AttributeList>\r\n        <ObjectList>\r\n");
            sb.Append(string.Join("\r\n", items));
            sb.Append("\r\n        </ObjectList>\r\n      </Hmi.Screen.ScreenLayer>\r\n    </ObjectList>\r\n  </Hmi.Screen.Screen>\r\n</Document>\r\n");
            return sb.ToString();
        }
    }

    /// <summary>Vzorec IO polja: 4 cela mesta + decimalke (0–6), npr. 3 → 9999.999.</summary>
    private static string Pattern(int decimals)
    {
        var d = Math.Clamp(decimals, 0, 6);
        return d == 0 ? "999999" : "9999." + new string('9', d);
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    // Glava dokumenta Openness V20 (kot v izvozu TIA_ToolKit; Created je fiksen, da se ponovno generiranje ne razlikuje)
    private const string Header =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Document>\r\n  <Engineering version=\"V20\" />\r\n  <DocumentInfo>\r\n" +
        "    <Created>2026-12-08T00:00:00.0000000Z</Created>\r\n    <ExportSetting>WithDefaults</ExportSetting>\r\n    <InstalledProducts>\r\n" +
        "      <Product>\r\n        <DisplayName>Totally Integrated Automation Portal</DisplayName>\r\n        <DisplayVersion>V20</DisplayVersion>\r\n      </Product>\r\n" +
        "      <OptionPackage>\r\n        <DisplayName>TIA Portal Openness</DisplayName>\r\n        <DisplayVersion>V20</DisplayVersion>\r\n      </OptionPackage>\r\n" +
        "      <Product>\r\n        <DisplayName>STEP 7 Professional</DisplayName>\r\n        <DisplayVersion>V20</DisplayVersion>\r\n      </Product>\r\n" +
        "      <Product>\r\n        <DisplayName>WinCC Basic/Comfort/Advanced</DisplayName>\r\n        <DisplayVersion>V20</DisplayVersion>\r\n      </Product>\r\n" +
        "    </InstalledProducts>\r\n  </DocumentInfo>\r\n";
}
