using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Assets_Editor
{
    public partial class ChristmasWindow : Window
    {
        public ChristmasWindow()
        {
            InitializeComponent();
        }

        public bool HideThisSeason => DontShowAgain.IsChecked == true;

        private void Close_Click(object? sender, RoutedEventArgs e) => Close();
    }
}
