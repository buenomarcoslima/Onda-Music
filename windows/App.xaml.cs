using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Onda.Core;
using WinForms = System.Windows.Forms;

namespace Onda;

/// <summary>Estado da instalação automática dos componentes (yt-dlp, Deno, FFmpeg).</summary>
public sealed class SetupState : ObservableBase
{
    string _message = "";
    public string Message { get => _message; set => Set(ref _message, value); }
    double _progress;
    public double Progress { get => _progress; set => Set(ref _progress, value); }
    bool _busy;
    public bool Busy { get => _busy; set { if (Set(ref _busy, value)) Raise(nameof(Visible)); } }
    bool _failed;
    public bool Failed { get => _failed; set { if (Set(ref _failed, value)) Raise(nameof(Visible)); } }
    public bool Visible => Busy || Failed;
}

public partial class App : Application
{
    public static PlayerService Player { get; private set; } = null!;
    public static LibraryService Library { get; private set; } = null!;
    public static DownloadService Downloads { get; private set; } = null!;
    public static SetupState Setup { get; } = new();

    static Mutex? _mutex;
    static EventWaitHandle? _showEvent;
    static WinForms.NotifyIcon? _tray;
    static OverlayWindow? _overlay;
    static MainWindow? _main;
    static bool _exiting;
    static CancellationTokenSource? _setupCts;
    static bool _updatePending;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var user = new string(Environment.UserName.Where(char.IsLetterOrDigit).ToArray());
        _mutex = new Mutex(true, "Onda.Single." + user, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting("Onda.Show." + user).Set(); } catch { }
            Environment.Exit(0);
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Onda.Show." + user);
        new Thread(() =>
        {
            while (!_exiting)
            {
                try { _showEvent.WaitOne(); } catch { return; }
                if (_exiting) return;
                Current?.Dispatcher.InvokeAsync(() => ShowMain());
            }
        }) { IsBackground = true, Name = "OndaShowListener" }.Start();

        DispatcherUnhandledException += (_, a) => { AppPaths.Log("UI: " + a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => AppPaths.Log("Fatal: " + a.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, a) => { AppPaths.Log("Task: " + a.Exception); a.SetObserved(); };

        AppPaths.EnsureDirs();
        AppSettings.Load();
        JobObject.Init();
        Library = new LibraryService();
        Library.Load();
        History.Canonicalize = Library.Canon;
        Player = new PlayerService();
        Downloads = new DownloadService();

        CreateTray();
        ApplyOverlay();
        Native.RegisterMediaKeys(() => Player.Toggle(), () => Player.Next(), () => Player.Prev(), () => Player.Stop());

        StartSetup();
        Task.Run(() =>
        {
            AudioCache.Trim(AppSettings.Current.CacheLimitMb * 1024L * 1024L, null);
            ThumbStore.Trim();
        });

        if (!e.Args.Contains("--minimized")) ShowMain();
        AppUpdates.Current.PromptRequested += () => { _updatePending = true; if (_main != null) ShowUpdateDialog(); };
        _ = AppUpdates.Current.StartupCheckAsync();
        Native.ScheduleTrim(4000);
    }

    // ---------- Componentes ----------

    public static void StartSetup()
    {
        if (Setup.Busy) return;
        if (Core.Tools.AllReady) { Setup.Failed = false; Setup.Busy = false; MaybeAutoUpdate(); return; }
        Setup.Failed = false; Setup.Busy = true; Setup.Progress = 0; Setup.Message = "Preparando componentes pela primeira vez…";
        _setupCts = new CancellationTokenSource();
        var ct = _setupCts.Token;
        Task.Run(async () =>
        {
            try
            {
                await Core.Tools.EnsureAsync((msg, pct) => Current?.Dispatcher.InvokeAsync(() => { Setup.Message = msg; Setup.Progress = pct; }), ct);
                Current?.Dispatcher.InvokeAsync(() => { Setup.Busy = false; Setup.Failed = false; });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                AppPaths.Log("Setup falhou: " + ex);
                Current?.Dispatcher.InvokeAsync(() =>
                {
                    Setup.Busy = false; Setup.Failed = true;
                    Setup.Message = "Não consegui baixar os componentes: " + ex.Message + " (detalhes em %LOCALAPPDATA%\\Onda\\logs\\onda.log)";
                });
            }
        });
    }

    static void MaybeAutoUpdate()
    {
        if ((DateTime.UtcNow - AppSettings.Current.LastUpdateCheckUtc).TotalDays < 3) return;
        Task.Run(async () =>
        {
            try { await YtDlp.UpdateAsync(CancellationToken.None); } catch { }
        });
    }

    // ---------- Janelas ----------

    public static void ShowMain()
    {
        if (_exiting) return;
        if (_main == null)
        {
            _main = new MainWindow();
            _main.Closed += (_, _) => { _main = null; PathToImageConverter.Clear(); Native.ScheduleTrim(); };
            _main.Show();
        }
        else
        {
            if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
            _main.Show();
        }
        _main.Activate();
        _main.Topmost = true; _main.Topmost = false;
        if (_updatePending) ShowUpdateDialog();
    }

    /// <summary>Mostra o diálogo de atualização sobre a janela principal (sem travar a abertura).</summary>
    public static void ShowUpdateDialog()
    {
        _updatePending = false;
        Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_main != null && AppUpdates.Current.Available) UpdateDialog.Show(_main);
        }, DispatcherPriority.ApplicationIdle);
    }

    public static void ApplyOverlay()
    {
        var s = AppSettings.Current;
        if (s.OverlayEnabled)
        {
            if (_overlay == null) { _overlay = new OverlayWindow(); _overlay.Show(); }
            else _overlay.Reposition();
        }
        else if (_overlay != null)
        {
            _overlay.Close();
            _overlay = null;
            Native.ScheduleTrim();
        }
    }

    // ---------- Bandeja ----------

    static void CreateTray()
    {
        var iconStream = GetResourceStream(new Uri("pack://application:,,,/Resources/onda.ico")).Stream;
        var menu = new WinForms.ContextMenuStrip();
        var open = new WinForms.ToolStripMenuItem("Abrir Onda");
        var play = new WinForms.ToolStripMenuItem("Reproduzir / Pausar");
        var next = new WinForms.ToolStripMenuItem("Próxima");
        var prev = new WinForms.ToolStripMenuItem("Anterior");
        var exit = new WinForms.ToolStripMenuItem("Sair");
        open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        open.Click += (_, _) => ShowMain();
        play.Click += (_, _) => Player.Toggle();
        next.Click += (_, _) => Player.Next();
        prev.Click += (_, _) => Player.Prev();
        exit.Click += (_, _) => ExitApp();
        menu.Items.AddRange(new WinForms.ToolStripItem[] { open, new WinForms.ToolStripSeparator(), play, next, prev, new WinForms.ToolStripSeparator(), exit });
        menu.Opening += (_, _) => play.Text = Player.IsPlaying ? "Pausar" : "Reproduzir";

        _tray = new WinForms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(iconStream),
            Text = "Onda",
            Visible = true,
            ContextMenuStrip = menu
        };
        _tray.MouseClick += (_, a) => { if (a.Button == WinForms.MouseButtons.Left) ShowMain(); };
    }

    /// <summary>Fecha o programa por completo (inclusive yt-dlp/ffmpeg em andamento).</summary>
    public static void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            Library.SaveNow();
            AppSettings.Current.Save();
            Downloads.CancelAll();
            Player.Stop();
            Native.UnregisterMediaKeys();
            _setupCts?.Cancel();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            try { _showEvent?.Set(); } catch { }
        }
        catch (Exception ex) { AppPaths.Log("Saída: " + ex.Message); }
        Environment.Exit(0);
    }
}
