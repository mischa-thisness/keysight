using System.Windows;
using System.Windows.Threading;
using WpfButton = System.Windows.Controls.Button;
using WpfOrientation = System.Windows.Controls.Orientation;
using WpfStackPanel = System.Windows.Controls.StackPanel;
using WpfTextBlock = System.Windows.Controls.TextBlock;

namespace KeySightWin.UI;

/// <summary>
/// Modal, always-on-top prompt shown before the agent API writes one binding to the keyboard's EEPROM.
/// It denies by default: Enter, Esc, closing the window and the timeout all mean "do not flash".
/// Must be called on the UI thread.
/// </summary>
public static class AgentFlashConfirmDialog
{
    public static bool Show(string target, string keycodeHex, string keycodeName, TimeSpan timeout)
    {
        bool approved = false;
        var win = new Window
        {
            Title = "KeySight — Confirm keyboard flash",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            Topmost = true,
            ShowInTaskbar = true,
            MinWidth = 420,
            MaxWidth = 560
        };

        var panel = new WpfStackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new WpfTextBlock
        {
            Text = "An AI agent wants to write to your keyboard's firmware memory (EEPROM).",
            FontWeight = FontWeights.SemiBold,
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new WpfTextBlock
        {
            Text = $"Target:  {target}\nNew binding:  {keycodeName}  ({keycodeHex})",
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new WpfTextBlock
        {
            Text = "The change is stored on the keyboard itself and follows it to every computer. Allow it only if you asked for this change.",
            Margin = new Thickness(0, 12, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        var countdown = new WpfTextBlock { Margin = new Thickness(0, 12, 0, 0), Opacity = 0.7 };
        panel.Children.Add(countdown);

        var buttons = new WpfStackPanel
        {
            Orientation = WpfOrientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        var allow = new WpfButton { Content = "Allow this flash", MinWidth = 130, Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 10, 0) };
        var deny = new WpfButton { Content = "Don't allow", MinWidth = 110, Padding = new Thickness(10, 5, 10, 5), IsDefault = true, IsCancel = true };
        allow.Click += (_, _) => { approved = true; win.Close(); };
        deny.Click += (_, _) => win.Close();
        buttons.Children.Add(allow);
        buttons.Children.Add(deny);
        panel.Children.Add(buttons);
        win.Content = panel;

        var deadline = DateTime.UtcNow + timeout;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        void Tick()
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                win.Close();
                return;
            }
            countdown.Text = $"Closes without flashing in {Math.Ceiling(left.TotalSeconds):0} s.";
        }
        timer.Tick += (_, _) => Tick();
        win.Loaded += (_, _) =>
        {
            Tick();
            timer.Start();
            win.Activate();
            deny.Focus();
        };
        win.Closed += (_, _) => timer.Stop();

        win.ShowDialog();
        return approved;
    }
}
