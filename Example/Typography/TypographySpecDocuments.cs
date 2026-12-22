using System.Collections.Generic;
using Godot;
using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Example.Typography;

/// <summary>
/// Self-explanatory language specification documents. Each document states the conventions its language uses
/// and then demonstrates them with rendered examples; the final test block names the behavior checked by the
/// document's pixel baseline.
/// </summary>
public static class TypographySpecDocuments
{
    /// <summary>Which language specification document to build.</summary>
    public enum SampleId
    {
        /// <summary>Simplified Chinese (clreq).</summary>
        ChineseSimplified,

        /// <summary>Traditional Chinese (clreq).</summary>
        ChineseTraditional,

        /// <summary>Japanese (jlreq).</summary>
        Japanese,

        /// <summary>Korean (klreq).</summary>
        Korean,

        /// <summary>English (UAX #14 and hyphenation).</summary>
        English,

        /// <summary>Arabic and Hebrew (bidi).</summary>
        RightToLeft,

        /// <summary>Simplified Chinese in vertical columns.</summary>
        ChineseSimplifiedVertical,

        /// <summary>Traditional Chinese in vertical columns.</summary>
        ChineseTraditionalVertical,

        /// <summary>Japanese in vertical columns.</summary>
        JapaneseVertical,
    }

    /// <summary>What a block is, which decides how the document sets it.</summary>
    public enum BlockKind
    {
        /// <summary>A document title.</summary>
        Heading,

        /// <summary>A normative clause of the language specification.</summary>
        Clause,

        /// <summary>A rendered demonstration of the preceding clause.</summary>
        Example,

        /// <summary>A named test example checked against the document baseline.</summary>
        Test,
    }

    /// <summary>One paragraph of a specification document.</summary>
    public readonly record struct Block(
        BlockKind Kind,
        string Text,
        string Reading = "",
        RubyDistribution Distribution = RubyDistribution.Mono,
        EmphasisMarkStyle Emphasis = EmphasisMarkStyle.None,
        int? FirstLineIndent = null);

    /// <summary>Vertical variant integrated after the horizontal specification, or null when the language has none.</summary>
    /// <param name="sample">Which language document.</param>
    /// <returns>The vertical variant, if the language has vertical conventions.</returns>
    public static SampleId? VerticalVariant(SampleId sample) => sample switch
    {
        SampleId.ChineseSimplified => SampleId.ChineseSimplifiedVertical,
        SampleId.ChineseTraditional => SampleId.ChineseTraditionalVertical,
        SampleId.Japanese => SampleId.JapaneseVertical,
        _ => null,
    };

    /// <summary>Language tag used by a specification document.</summary>
    /// <param name="sample">Which language.</param>
    /// <returns>A BCP-47 tag.</returns>
    public static string LanguageTagFor(SampleId sample) => sample switch
    {
        SampleId.ChineseSimplified => "zh-Hans",
        SampleId.ChineseTraditional => "zh-Hant",
        SampleId.Japanese => "ja",
        SampleId.Korean => "ko",
        SampleId.English => "en",
        SampleId.ChineseSimplifiedVertical => "zh-Hans",
        SampleId.ChineseTraditionalVertical => "zh-Hant",
        SampleId.JapaneseVertical => "ja",
        _ => "und",
    };

    /// <summary>Build a specification document's elements.</summary>
    /// <param name="sample">Which language.</param>
    /// <param name="font">Font the text is shaped with.</param>
    /// <param name="fontSize">Body size in pixels.</param>
    /// <param name="color">Text colour.</param>
    /// <returns>Elements in reading order.</returns>
    public static List<DrawElement> Build(SampleId sample, Font font, int fontSize, Color color)
    {
        var elements = new List<DrawElement>();

        foreach (Block block in BlocksOf(sample))
        {
            int size = block.Kind switch
            {
                BlockKind.Heading => Mathf.RoundToInt(fontSize * 1.35f),
                BlockKind.Test => Mathf.RoundToInt(fontSize * 1.05f),
                _ => fontSize,
            };
            Color tint = block.Kind switch
            {
                BlockKind.Clause => new Color(color.R, color.G, color.B, 0.72f),
                BlockKind.Test => new Color(color.R, color.G, color.B, 0.82f),
                _ => color,
            };

            elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = block.Text,
                Font = font,
                FontSize = size,
                Color = tint,
                EmphasisMark = block.Emphasis,
                Ruby = block.Reading.Length == 0
                    ? null
                    : new RubySpec { Text = block.Reading, Distribution = block.Distribution },
                ParagraphSettings = new ParagraphSettings
                {
                    LanguageTag = LanguageTagFor(sample),
                    FirstLineIndent = block.FirstLineIndent,
                    Alignment = block.Kind == BlockKind.Test ? TextAlignment.Left : null,
                    SpacingAfter = block.Kind switch
                    {
                        BlockKind.Heading => 6f,
                        BlockKind.Clause => 2f,
                        _ => 10f,
                    },
                },
                ExtensionId = -1,
                TextEffectId = -1,
            });
            elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Font = font,
                FontSize = size,
                IsParagraphBreak = true,
                ExtensionId = -1,
                TextEffectId = -1,
            });
        }

        return elements;
    }

    private static Block[] BlocksOf(SampleId sample) => sample switch
    {
        SampleId.ChineseSimplified => ChineseSimplified(),
        SampleId.ChineseTraditional => ChineseTraditional(),
        SampleId.Japanese => Japanese(),
        SampleId.Korean => Korean(),
        SampleId.English => English(),
        SampleId.ChineseSimplifiedVertical => ChineseSimplifiedVertical(),
        SampleId.ChineseTraditionalVertical => ChineseTraditionalVertical(),
        SampleId.JapaneseVertical => JapaneseVertical(),
        _ => RightToLeft(),
    };

    private static Block[] ChineseSimplified() =>
    [
        new(BlockKind.Heading, "简体中文排版规范（clreq）"),
        new(BlockKind.Clause, "行首禁则：句号、逗号、顿号、分号、冒号、问号、惊叹号、收尾引号与收尾括号不得出现在行首；行末禁则：开引号与开括号不得出现在行末。", FirstLineIndent: 2),
        new(BlockKind.Example, "测试示例：他说：「不要以标点开头。」于是写下：标点、引号、括号，都不能独自起行。", FirstLineIndent: 2),
        new(BlockKind.Clause, "标点挤压只压缩相邻且空白冗余的标点对：」。、。」、」，、」：、！？、：「 等压缩；空引号「」、省略号……、破折号——与间隔号·不压缩。", FirstLineIndent: 2),
        new(BlockKind.Example, "测试示例：他说：「好。」她答：「再見！」……——「」：标点挤压与保持原宽的标点并列出现。", FirstLineIndent: 2),
        new(BlockKind.Clause, "中西文之间插入四分之一 em 间隙；首行缩进两个字，整段两端对齐。", FirstLineIndent: 2),
        new(BlockKind.Example, "在Godot引擎中使用C#与SkiaSharp进行中文与Latin混排。", FirstLineIndent: 2),
        new(BlockKind.Clause, "拼音注音排在基字上方，保留声调。", FirstLineIndent: 2),
        new(BlockKind.Example, "拼音注音", Reading: "pīn yīn zhù yīn", Distribution: RubyDistribution.Mono, FirstLineIndent: 2),
        new(BlockKind.Test, "测试：连续标点逐对检查，空引号、省略号与破折号不压缩；首行缩进、中西文间隙与拼音位置由本页基线覆盖。"),
    ];

    private static Block[] ChineseTraditional() =>
    [
        new(BlockKind.Heading, "繁體中文排版規範（clreq）"),
        new(BlockKind.Clause, "繁體中文使用直角引號「」與『』；文字中的彎引號按繁體顯示形式替換。", FirstLineIndent: 2),
        new(BlockKind.Example, "測試示例：他說「老師交代『明天交稿』」，於是稿子當天送到；彎引號“ ”與‘ ’顯示成「」與『』。", FirstLineIndent: 2),
        new(BlockKind.Clause, "省略號由兩個「…」組成，落在字面中央；句末標點與收尾引號相鄰時按標點擠壓規則處理。", FirstLineIndent: 2),
        new(BlockKind.Example, "測試示例：他翻到最後一頁，上面只有「其餘從略……」；行末組合「。」與「」」保持正確的擠壓。", FirstLineIndent: 2),
        new(BlockKind.Clause, "注音符號排在基字右側，一字一注；注文本身豎排，符號由上而下。", FirstLineIndent: 2),
        new(BlockKind.Example, "注音", Reading: "ㄓㄨˋ ㄧㄣ", Distribution: RubyDistribution.Mono, FirstLineIndent: 2),
        new(BlockKind.Example, "臺灣", Reading: "ㄊㄞˊ ㄨㄢ", Distribution: RubyDistribution.Mono, FirstLineIndent: 2),
        new(BlockKind.Test, "測試：直角引號、居中省略號、Bopomofo 注音與標點擠壓；本頁的繁體字形與注音位置由基線覆蓋。"),
    ];

    private static Block[] Japanese() =>
    [
        new(BlockKind.Heading, "日本語組版（jlreq）"),
        new(BlockKind.Clause, "行首禁則：句点、読点、閉じ括弧、小書き仮名や長音などの決められた文字は行頭に置かない；行末禁則：開き括弧は行末に置かない。", FirstLineIndent: 1),
        new(BlockKind.Example, "テスト例：今日は良い天気です。「明日も晴れる！」と彼は言った。", FirstLineIndent: 1),
        new(BlockKind.Clause, "句点が行末に来るとき、その後ろの半角分は日本語として保持される。", FirstLineIndent: 1),
        new(BlockKind.Example, "テスト例：この文章は行末の句点。次の行へ続く文章です。", FirstLineIndent: 1),
        new(BlockKind.Clause, "振り仮名は基字の上に置き、熟語はグループとして一つの注文にする。", FirstLineIndent: 1),
        new(BlockKind.Example, "振り仮名", Reading: "ふりがな", Distribution: RubyDistribution.Group, FirstLineIndent: 1),
        new(BlockKind.Clause, "圏点は文字の上に置き、行の高さに必要な帯を確保する。", FirstLineIndent: 1),
        new(BlockKind.Example, "強調", Emphasis: EmphasisMarkStyle.Dot, FirstLineIndent: 1),
        new(BlockKind.Test, "テスト：禁則、行末の半角保持、振り仮名と圏点の位置を、このページのピクセル基線で確認する。"),
    ];

    private static Block[] Korean() =>
    [
        new(BlockKind.Heading, "한국어 조판 규범 (klreq)"),
        new(BlockKind.Clause, "행두 금지: 마침표, 쉼표, 닫는 괄호와 닫는 따옴표는 행의 첫 자리에 오지 않는다. 행말 금지: 여는 괄호와 여는 따옴표는 행의 끝에 오지 않는다.", FirstLineIndent: 2),
        new(BlockKind.Example, "테스트 예: 그는 말했다. “안녕하세요!” 그리고는 조용히 웃었다.", FirstLineIndent: 2),
        new(BlockKind.Clause, "가로쓰기에서 문장 부호는 좁은 형태로 표시된다: 마침표는 . 처럼, 쉼표는 , 처럼 보인다.", FirstLineIndent: 2),
        new(BlockKind.Example, "테스트 예: 한글과 漢字, Latin을 한 줄에 섞어 쓴다. 123 Numbers also flow here.", FirstLineIndent: 2),
        new(BlockKind.Clause, "klreq에는 주석(루비) 규약이 없다. 한국어 문서에는 주석을 붙이지 않는다.", FirstLineIndent: 2),
        new(BlockKind.Test, "테스트: 행두·행말 금지, 좁은 문장 부호, 한글·한자·Latin 혼합의 위치를 이 페이지 기준 이미지로 확인한다."),
    ];

    private static Block[] English() =>
    [
        new(BlockKind.Heading, "English typography specification"),
        new(BlockKind.Clause, "Line breaking follows UAX #14 at spaces and allowed word boundaries; words are not measured character by character.", FirstLineIndent: 0),
        new(BlockKind.Example, "Test example: The quick brown fox jumps over the lazy dog, and the dog does not seem to mind at all.", FirstLineIndent: 0),
        new(BlockKind.Clause, "With automatic hyphenation enabled, a narrow measure may break a word at its language patterns and draw the hyphen the assembler inserted.", FirstLineIndent: 0),
        new(BlockKind.Example, "Test example: Typography is the arrangement of implementation details that a reader never notices.", FirstLineIndent: 0),
        new(BlockKind.Clause, "Justification distributes space between words; the last line of a paragraph remains ragged.", FirstLineIndent: 0),
        new(BlockKind.Example, "The last line should stay short, while the lines above it fill the measure evenly.", FirstLineIndent: 0),
        new(BlockKind.Test, "Test: UAX #14 breaks, hyphenation, and justification are checked against this page's recorded image."),
    ];

    private static Block[] RightToLeft() =>
    [
        new(BlockKind.Heading, "Right-to-left typography specification"),
        new(BlockKind.Clause, "Paragraph direction comes from the declared language, not from the first character: Arabic and Hebrew paragraphs fill from the right edge.", FirstLineIndent: 0),
        new(BlockKind.Example, "اختبار: هذا نص عربي من اليمين إلى اليسار، يحتوي على English و 123.", FirstLineIndent: 0),
        new(BlockKind.Example, "בדיקה: זהו טקסט עברי הנכתב מימין לשמאל, עם English ו־123.", FirstLineIndent: 0),
        new(BlockKind.Clause, "Mixed runs are placed in visual order; paired brackets and quotation marks are mirrored when the paragraph direction requires it.", FirstLineIndent: 0),
        new(BlockKind.Example, "اختبار (مختلط): [123] و \"English\" داخل نص عربي.", FirstLineIndent: 0),
        new(BlockKind.Test, "Test: paragraph direction, visual run order, and mirrored paired marks are checked against this page's recorded image."),
    ];

    private static Block[] ChineseSimplifiedVertical() =>
    [
        new(BlockKind.Heading, "简体中文直排规范（clreq）"),
        new(BlockKind.Clause, "直排时每一行是一列，列从右向左推进；标点沿列向下排列，行首禁则与行末禁则仍然适用。", FirstLineIndent: 2),
        new(BlockKind.Example, "直排示例：右边第一列开始，文字自上而下，读完一列再读左边一列。", FirstLineIndent: 2),
        new(BlockKind.Clause, "直排标点使用竖排字形：逗号、句号、顿号与引号都沿列方向放置；相邻标点的挤压规则不变。", FirstLineIndent: 2),
        new(BlockKind.Example, "测试示例：他说：「好。」她答：「再見！」", FirstLineIndent: 2),
        new(BlockKind.Clause, "西文单词和数字在直排中整体旋转四分之一圈，字体保持基线一致；拼音注音在列旁保持竖排。", FirstLineIndent: 2),
        new(BlockKind.Example, "直排中的 Godot 4.7 与 SkiaSharp 保持正立旋转。", FirstLineIndent: 2),
        new(BlockKind.Example, "拼音", Reading: "pīn yīn", Distribution: RubyDistribution.Mono, FirstLineIndent: 2),
        new(BlockKind.Test, "测试：列序从右向左、竖排标点与旋转西文均由本页基线检查。"),
    ];

    private static Block[] ChineseTraditionalVertical() =>
    [
        new(BlockKind.Heading, "繁體中文直排規範（clreq）"),
        new(BlockKind.Clause, "直排欄位由右向左排列，列內文字由上而下；直角引號與句號使用豎排字形。", FirstLineIndent: 2),
        new(BlockKind.Example, "直排測試：右起「引號」、『內層』與句號。", FirstLineIndent: 2),
        new(BlockKind.Clause, "注音符號排在基字右側，注文本身沿列向下；直排的收尾標點與懸掛規則依 clreq 處理。", FirstLineIndent: 2),
        new(BlockKind.Example, "注音", Reading: "ㄓㄨˋ ㄧㄣ", Distribution: RubyDistribution.Mono, FirstLineIndent: 2),
        new(BlockKind.Example, "臺灣", Reading: "ㄊㄞˊ ㄨㄢ", Distribution: RubyDistribution.Mono, FirstLineIndent: 2),
        new(BlockKind.Test, "測試：直排列序、直角引號、Bopomofo 與豎排標點由本頁基線檢查。"),
    ];

    private static Block[] JapaneseVertical() =>
    [
        new(BlockKind.Heading, "日本語の縦組（jlreq）"),
        new(BlockKind.Clause, "縦組では列が右から左へ進み、列内の文字は上から下へ組まれる。禁則は行頭・行末とも縦組の基準で判定する。", FirstLineIndent: 1),
        new(BlockKind.Example, "縦組テスト：今日は良い天気です。「明日も晴れる！」", FirstLineIndent: 1),
        new(BlockKind.Clause, "振り仮名は基字の右側に置き、注文は縦に読む。圏点は列の右側に置かれる。", FirstLineIndent: 1),
        new(BlockKind.Example, "振り仮名", Reading: "ふりがな", Distribution: RubyDistribution.Group, FirstLineIndent: 1),
        new(BlockKind.Example, "強調", Emphasis: EmphasisMarkStyle.Dot, FirstLineIndent: 1),
        new(BlockKind.Clause, "縦組の欧文は必要に応じて横倒しにし、数字や単位は一つのまとまりとして扱う。", FirstLineIndent: 1),
        new(BlockKind.Example, "縦組の Godot 4.7 と SkiaSharp。", FirstLineIndent: 1),
        new(BlockKind.Test, "テスト：列の右から左への順序、振り仮名、圏点と縦組禁則をこのページの基線で確認する。"),
    ];
}
