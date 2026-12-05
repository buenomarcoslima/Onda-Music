using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Onda.Core;

namespace Onda;

/// <summary>Telas "Receber" e "Enviar" da sincronização da biblioteca pela rede (docs/sincronizacao.md).</summary>
static class SyncDialogs
{
    static Style S(string key) => (Style)Application.Current.FindResource(key);

    static TextBlock Muted(string text, double top = 6) => new()
    {
        Text = text, Foreground = Dialogs.R("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0)
    };

    /// <summary>Mostra o PIN e espera o outro aparelho. Devolve o resumo do que mudou, ou null se não houve troca.</summary>
    public static string? Receive(Window owner)
    {
        var w = Dialogs.Make(owner, "Receber biblioteca", 460);
        var cts = new CancellationTokenSource();
        string? result = null;
        DateTime expires = DateTime.MaxValue;

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        root.Children.Add(new TextBlock { Text = "Digite este PIN no outro aparelho", FontSize = 16, FontWeight = FontWeights.SemiBold });
        root.Children.Add(Muted("No celular ou em outro PC: Configurações → Sincronizar pela rede → Enviar."));
        var pinText = new TextBlock
        {
            Text = "······", FontSize = 46, FontWeight = FontWeights.Bold, Foreground = Dialogs.R("Accent"),
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0)
        };
        var timeText = new TextBlock { Foreground = Dialogs.R("Muted"), HorizontalAlignment = HorizontalAlignment.Center };
        root.Children.Add(pinText);
        root.Children.Add(timeText);
        var ips = SyncProtocol.LocalNetworks().Select(n => n.Address.ToString()).Distinct().ToList();
        root.Children.Add(Muted(ips.Count == 0
            ? "Este PC não parece estar conectado a uma rede."
            : "Endereço deste PC, se o outro aparelho pedir: " + string.Join("  ou  ", ips), 14));
        root.Children.Add(Muted("Se o Windows perguntar sobre o firewall, permita o Onda em redes privadas. " +
                                "Em rede pública ou de visitantes, a sincronização costuma ser bloqueada.", 8));
        var status = Muted("Preparando…", 12);
        root.Children.Add(status);
        var close = new Button { Content = "Cancelar", Style = S("GhostButton"), IsCancel = true };
        root.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0), Children = { close }
        });
        w.Content = root;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            var left = expires - DateTime.UtcNow;
            timeText.Text = left > TimeSpan.Zero && left < TimeSpan.FromHours(1) ? $"Vale por mais {left:m\\:ss}" : "";
        };

        string? summary = null;
        var receiver = new SyncReceiver
        {
            DeviceName = Environment.MachineName,
            Exchange = json => w.Dispatcher.InvokeAsync(() =>
            {
                var s = App.Library.ImportJson(json);
                summary = MainWindow.ImportText(s);
                return App.Library.ExportJson();
            }).Task
        };
        receiver.PinChanged += (pin, until) => w.Dispatcher.BeginInvoke(() =>
        {
            pinText.Text = pin[..3] + " " + pin[3..];
            expires = until;
            timer.Start();
            if (status.Text == "Preparando…") status.Text = "Esperando o outro aparelho…";
        });
        receiver.Status += text => w.Dispatcher.BeginInvoke(() => status.Text = text);

        w.Loaded += async (_, _) =>
        {
            try
            {
                if (await receiver.RunAsync(cts.Token))
                {
                    timer.Stop();
                    pinText.Text = "✓";
                    timeText.Text = "";
                    result = summary;
                    status.Text = "Sincronizado. " + summary;
                    close.Content = "Fechar";
                    App.Library.SaveNow();
                }
            }
            catch (OperationCanceledException) { }
            catch (SyncException ex) { timer.Stop(); pinText.Text = "—"; status.Text = ex.Message; status.Foreground = Dialogs.R("Coral"); }
            catch (Exception ex)
            {
                AppPaths.Log("Receber biblioteca: " + ex);
                timer.Stop(); status.Text = "Erro: " + ex.Message; status.Foreground = Dialogs.R("Coral");
            }
        };
        w.Closed += (_, _) => { timer.Stop(); cts.Cancel(); };   // fechar a tela desliga o servidor
        w.ShowDialog();
        return result;
    }

    /// <summary>Pede o PIN, acha o aparelho e troca. Devolve o resumo do que mudou, ou null se não houve troca.</summary>
    public static string? Send(Window owner)
    {
        var w = Dialogs.Make(owner, "Enviar biblioteca", 460);
        var cts = new CancellationTokenSource();
        string? result = null;
        bool working = false;

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        root.Children.Add(new TextBlock { Text = "Sincronizar com outro aparelho", FontSize = 16, FontWeight = FontWeights.SemiBold });
        root.Children.Add(Muted("No outro aparelho (PC, celular ou TV), abra Sincronizar pela rede → Receber e digite aqui o PIN que aparecer. " +
                                "Os dois ficam com a biblioteca juntada."));
        root.Children.Add(Muted("PIN", 14));
        var pinBox = new TextBox { MaxLength = 6, FontSize = 22, Margin = new Thickness(0, 4, 0, 0) };
        pinBox.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsAsciiDigit);
        root.Children.Add(pinBox);

        var manual = new StackPanel { Visibility = Visibility.Collapsed };
        manual.Children.Add(Muted("Endereço do outro aparelho (aparece na tela Receber), por exemplo 192.168.0.12", 14));
        var addrBox = new TextBox { Margin = new Thickness(0, 4, 0, 0) };
        manual.Children.Add(addrBox);
        root.Children.Add(manual);

        var status = Muted("", 12);
        root.Children.Add(status);
        var cancel = new Button { Content = "Cancelar", Style = S("GhostButton"), IsCancel = true };
        var go = new Button { Content = "Sincronizar", Style = S("PrimaryButton"), IsDefault = true, Margin = new Thickness(10, 0, 0, 0) };
        root.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0), Children = { cancel, go }
        });
        w.Content = root;

        void Say(string text, bool error = false)
        {
            status.Text = text;
            status.Foreground = Dialogs.R(error ? "Coral" : "Muted");
        }

        go.Click += async (_, _) =>
        {
            if (working) return;
            if (result != null) { w.Close(); return; }
            var pin = pinBox.Text.Trim();
            if (!SyncProtocol.IsPin(pin)) { Say("O PIN tem 6 números.", true); pinBox.Focus(); return; }
            working = true;
            go.IsEnabled = false;
            try
            {
                SyncPeer? peer;
                if (manual.Visibility == Visibility.Visible && addrBox.Text.Trim().Length > 0)
                {
                    var ep = SyncProtocol.ParseAddress(addrBox.Text)
                             ?? throw new SyncException("Endereço inválido. Use o formato 192.168.0.12.");
                    peer = new SyncPeer(ep, ep.Address.ToString());
                }
                else
                {
                    Say("Procurando o aparelho na rede…");
                    peer = await SyncSender.DiscoverAsync(pin, TimeSpan.FromSeconds(5), cts.Token);
                    if (peer == null)
                    {
                        manual.Visibility = Visibility.Visible;
                        Say("Nenhum aparelho com esse PIN respondeu. Confira o PIN, se a tela Receber está aberta e se os dois " +
                            "estão na mesma rede. Ou digite o endereço do outro aparelho e tente de novo.", true);
                        addrBox.Focus();
                        return;
                    }
                }
                Say("Trocando as bibliotecas com " + (peer.Name.Length > 0 ? peer.Name : peer.Endpoint.Address.ToString()) + "…");
                var reply = await SyncSender.ExchangeAsync(peer.Endpoint, pin, App.Library.ExportJson(), cts.Token);
                var s = App.Library.ImportJson(reply);
                result = MainWindow.ImportText(s);
                Say("Sincronizado. " + result);
                go.Content = "Fechar";
                cancel.Visibility = Visibility.Collapsed;
            }
            catch (OperationCanceledException) { }
            catch (SyncException ex) { Say(ex.Message, true); }
            catch (Exception ex)
            {
                AppPaths.Log("Enviar biblioteca: " + ex);
                Say("Não foi possível sincronizar: " + ex.Message, true);
            }
            finally
            {
                working = false;
                go.IsEnabled = true;
            }
        };
        w.Loaded += (_, _) => pinBox.Focus();
        w.Closed += (_, _) => cts.Cancel();
        w.ShowDialog();
        return result;
    }
}
