using System.Windows;
using System.Windows.Input;

namespace ParentalControl.Admin.Views;

public partial class MasterCodeDialog : Window
{
    public MasterCodeDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => CodeBox.Focus();
    }

    private void OK_Click(object sender, RoutedEventArgs e) => TrySubmit();

    private void CodeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) TrySubmit();
    }

    private void TrySubmit()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (CodeBox.Password != MasterCode.Value)
        {
            ErrorText.Text = "Incorrect code. Try again.";
            ErrorText.Visibility = Visibility.Visible;
            CodeBox.Clear();
            CodeBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
