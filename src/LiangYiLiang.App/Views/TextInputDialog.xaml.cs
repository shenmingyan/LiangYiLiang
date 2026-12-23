using System.Windows;
using System.Windows.Input;

namespace LiangYiLiang.App.Views;

public partial class TextInputDialog : Window
{
    public TextInputDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => Editor.Focus();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                Confirm();
                e.Handled = true;
            }
        };
    }

    public string ResultText { get; private set; } = "";

    private void Add_Click(object sender, RoutedEventArgs e) => Confirm();

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm()
    {
        if (string.IsNullOrWhiteSpace(Editor.Text))
        {
            return;
        }

        ResultText = Editor.Text;
        DialogResult = true;
    }
}
