using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.Forms;
using DeskKit.UI.Forms;

namespace DeskKit.UI.Tests;

/// <summary>扁平按鈕的 <c>accent</c> 和 <c>flush</c>，所有畫面共用 Look/Styles.axaml 的寫法。</summary>
public sealed partial class FlatButtonTests
{
    // 別的測試同時在執行，可能在自己的 bin 裡暫時放讀不到的資料夾，碰到了要跳過
    private static readonly EnumerationOptions AllFolders = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
    };

    // 每個畫面各寫一份的話，改顏色或對齊時會漏改
    [Fact]
    public void NoViewRedefinesFlatButtons()
    {
        var shared = Path.Combine(Repo.Root, "src", "DeskKit.UI", "Look", "Styles.axaml");
        var files = Directory.EnumerateFiles(Repo.Root, "*.axaml", AllFolders)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !string.Equals(f, shared, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Contains(files, f => f.EndsWith("FormView.axaml", StringComparison.Ordinal));

        var redefined = files
            .SelectMany(f => XDocument.Load(f).Descendants().Where(e => e.Name.LocalName == "Style")
                .Select(s => (string?)s.Attribute("Selector") ?? "")
                .Where(selector => FlatButton().IsMatch(selector))
                .Select(selector => $"{Path.GetRelativePath(Repo.Root, f)}：{selector}"))
            .ToList();

        Assert.True(redefined.Count == 0, $"這些樣式要改用 Styles.axaml 的 class：{Environment.NewLine}{string.Join(Environment.NewLine, redefined)}");
    }

    [Fact]
    public Task AccentFlatButton_UsesTheAccentColor() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            Assert.Same(gallery.FindResource("DeskKitAccentBrush"), gallery.AccentFlush.Foreground);
            Assert.Same(gallery.FindResource("DeskKitTextBrush"), gallery.Flat.Foreground);

            // Windows 11 的無框按鈕：滑鼠移過只多一塊淡灰底，字不變色
            gallery.MouseMove(Shown.Area(gallery.AccentFlush).Center);
            Assert.True(gallery.AccentFlush.IsPointerOver);
            Assert.Same(gallery.FindResource("DeskKitAccentBrush"), gallery.AccentFlush.Foreground);
            Assert.Same(gallery.FindResource("DeskKitSubtleHoverBrush"), gallery.AccentFlush.Background);
            gallery.MouseMove(new Point(1, 1));
        }
    });

    // 滑鼠移過去的那一列已經是淡灰底，上面的按鈕滑過時要再深一點，才看得出停在哪一個
    [Fact]
    public Task FlatButton_OnAHoveredRow_IsDarkerThanTheRow() => HeadlessApp.OnGallery(gallery =>
    {
        ((Panel)gallery.Flat.Parent!).Classes.Add("onhover");
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            Assert.Equal(Avalonia.Media.Brushes.Transparent, gallery.Flat.Background);
            gallery.MouseMove(Shown.Area(gallery.Flat).Center);
            Assert.Same(gallery.FindResource("DeskKitLineBrush"), gallery.Flat.Background);
            gallery.MouseMove(new Point(1, 1));
        }
    });

    // 「載入清單」旁邊都是文字，用主題色才看得出可以按
    [Fact]
    public Task LoadButtons_UseTheAccentColor() => HeadlessApp.Run(() =>
    {
        using var window = new FormWindow(FormWindow.Model());
        foreach (var field in new[] { "預設頻道", "要通知的頻道" })
            Assert.Same(window.FindResource("DeskKitAccentBrush"), window.LoadButton(field).Foreground);
    });

    // 「載入清單」在下拉選單下面，不加 flush，字就和選單裡的字對齊
    [Fact]
    public Task LoadButton_LinesUpWithTheTextInTheBox() => HeadlessApp.Run(() =>
    {
        SettingField room = new("room", "預設頻道", FieldKind.Choice) { LoadsChoices = true, Choices = [new("1", "一般")] };
        using var window = new FormWindow(FormWindow.Model(new() { ["room"] = "1" }, fields: [room]));
        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            window.Look.Apply(look);
            window.UpdateLayout();

            var chosen = Assert.Single(window.Input<ChoiceBox>("預設頻道").GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "一般");
            var text = Assert.Single(window.LoadButton("預設頻道").GetVisualDescendants().OfType<TextBlock>());
            var offset = Shown.WholeArea(text).Left - Shown.WholeArea(chosen).Left;
            Assert.True(Math.Abs(offset) < 1, $"{look}：「載入清單」的字比選單裡的字往右 {offset:0.#}。");
        }
    });

    // 三種風格的內距不一樣，每一種都要對齊
    [Fact]
    public Task FlushFlatButton_LinesUpWithTheTextAbove() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();

            var text = Assert.Single(gallery.AccentFlush.GetVisualDescendants().OfType<TextBlock>());
            var offset = Shown.WholeArea(text).Left - Shown.WholeArea(gallery.AboveFlush).Left;
            Assert.True(Math.Abs(offset) < 1, $"{look}：按鈕上的字比上面的文字往右 {offset:0.#}。");
        }
    });

    // 只認 Button.flat 這個 class，不認 Button.flatter 這種名字
    [GeneratedRegex(@"(^|[\s>,])Button\.flat(?![\w-])")]
    private static partial Regex FlatButton();
}
