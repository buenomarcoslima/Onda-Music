using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Onda;

// Parte da MainWindow responsável pela barra de título personalizada.
// (Arquivo novo: não substitui nada, só acompanha o MainWindow.xaml.)
public partial class MainWindow
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

    void Window_SourceInitialized(object? sender, EventArgs e)
    {
        // Windows 11: mantém os cantos arredondados da janela (ignorado em versões sem suporte).
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(h, 33, ref round, sizeof(int)); // DWMWA_WINDOW_CORNER_PREFERENCE
        }
        catch { }
        UpdateChromeState();
    }

    void Window_StateChanged(object? sender, EventArgs e) => UpdateChromeState();

    void UpdateChromeState()
    {
        var max = WindowState == WindowState.Maximized;
        // Maximizada, a janela com WindowChrome invade a borda invisível do Windows: compensa com margem.
        RootGrid.Margin = max ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        MaxBtn.Content = max ? "\uE923" : "\uE922";   // restaurar / maximizar
        MaxBtn.ToolTip = max ? "Restaurar" : "Maximizar";
        WaveEngine.Refresh();   // minimizada, as ondas dela param
    }

    void MinimizeWindow_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    void MaximizeWindow_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    // Fechar a janela continua só destruindo a janela: a música segue tocando na bandeja.
    void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();
}
