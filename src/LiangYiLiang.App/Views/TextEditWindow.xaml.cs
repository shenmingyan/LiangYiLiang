using System.Windows;
using LiangYiLiang.App.Services;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Views;

public partial class TextEditWindow : Window
{
    private readonly LineController _controller;
    private readonly string _id;

    public TextEditWindow(LineController controller, LineItem item)
    {
        _controller = controller;
        _id = item.Id;
        InitializeComponent();
        Title = item.Kind == ItemKind.Link ? "编辑链接" : "编辑文本";
        Heading.Text = Title;
        Editor.Text = item.Text ?? "";
        Subheading.Text = item.Kind == ItemKind.Link
            ? "把内容改成一个 http/https 链接或普通文本，保存后会重新判断类型。"
            : "修改后保存，晾衣绳上的搜索会立即使用新内容。";
        Loaded += (_, _) =>
        {
            Editor.Focus();
            Editor.CaretIndex = Editor.Text.Length;
            Editor.SelectAll();
        };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_controller.UpdateText(_id, Editor.Text))
        {
            DialogResult = true;
            return;
        }

        ErrorText.Text = string.IsNullOrWhiteSpace(Editor.Text)
            ? "内容不能为空。"
            : "这段内容与晾衣绳上的另一项重复，未做修改。";
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
