using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Cavdeck.App.Controls;
using Cavdeck.App.Features.Diagnostics;
using Cavdeck.App.Features.Settings;
using Cavdeck.App.Localization;
using Cavdeck.Application.Abstractions;
using Cavdeck.Application.Settings;

namespace Cavdeck.App.Features.Updates;

internal enum WhatsNewDecision { None, Initialize, Notify }

/// <summary>One non-blocking notice per handled installed release; content lives on the official website.</summary>
public sealed class WhatsNewService(ApplicationState state, ISettingsStore settings,
    ToastService toasts, LocalizationService texts)
{
    private bool _started;

    internal static string CurrentVersionText =>
        typeof(WhatsNewService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ??
        typeof(WhatsNewService).Assembly.GetName().Version?.ToString() ?? "—";

    internal static Version? ParseReleaseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !Version.TryParse(value.Split('+', 2)[0], out var version) ||
            version.Build < 0 || version.Revision is not (-1 or 0))
            return null;

        // Published tags use exactly major.minor.patch, not the assembly's optional zero revision.
        return new Version(version.Major, version.Minor, version.Build);
    }

    internal static WhatsNewDecision Decide(Version? current, string? handledVersion, bool completedUpdate)
    {
        if (current is null)
            return WhatsNewDecision.None;

        var handled = ParseReleaseVersion(handledVersion);
        if (handled is null)
            return completedUpdate ? WhatsNewDecision.Notify : WhatsNewDecision.Initialize;

        return current > handled ? WhatsNewDecision.Notify : WhatsNewDecision.None;
    }

    public void Start(Window owner, bool completedUpdate)
    {
        if (_started) return;
        _started = true;
        try
        {
            var current = ParseReleaseVersion(CurrentVersionText);
            var decision = Decide(current, state.Preferences.LastWhatsNewHandledVersion, completedUpdate);
            if (current is null || decision == WhatsNewDecision.None)
                return;

            if (decision == WhatsNewDecision.Initialize)
            {
                _ = HandleAsync(current, notify: false);
                return;
            }

            // Wait for the existing shell to be in the foreground. Never activate it ourselves.
            var pending = true;
            void Detach()
            {
                pending = false;
                owner.Activated -= OnActivated;
                owner.Closed -= OnClosed;
            }

            void TryNotify()
            {
                if (!pending || !owner.IsActive || !owner.IsVisible || !owner.IsEnabled ||
                    owner.WindowState == WindowState.Minimized)
                    return;

                Detach();
                _ = HandleAsync(current, notify: true);
            }

            void ScheduleNotification() =>
                owner.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(TryNotify));

            void OnActivated(object? sender, EventArgs args) => ScheduleNotification();
            void OnClosed(object? sender, EventArgs args) => Detach();

            owner.Activated += OnActivated;
            owner.Closed += OnClosed;
            ScheduleNotification();
        }
        catch (Exception exception)
        {
            // The notice is optional and must never prevent the application from starting.
            DiagnosticLog.Current.Queue("whats-new", exception);
        }
    }

    private async Task HandleAsync(Version version, bool notify)
    {
        try
        {
            var versionText = version.ToString(3);
            if (notify)
            {
                toasts.Show(new ToastRequest
                {
                    Title = string.Format(texts["WhatsNew_UpdateCompleted"], versionText),
                    Message = texts["WhatsNew_Description"],
                    Tone = ToastTone.Success,
                    Duration = TimeSpan.FromSeconds(10),
                    ActionLabelKey = "WhatsNew_ViewChanges",
                    Action = () => OpenChangelog(texts, toasts)
                });
            }

            // Handled, not read: do not wait for interaction or repeatedly remind the user.
            state.Preferences.LastWhatsNewHandledVersion = versionText;
            await settings.SaveAsync(state.Preferences);
        }
        catch (Exception exception)
        {
            DiagnosticLog.Current.Queue("whats-new", exception);
        }
    }

    // Both About and the notification use the same fixed official URL and current UI language.
    internal static bool OpenChangelog(LocalizationService texts, ToastService? toasts)
    {
        try
        {
            var url = AboutResourceLinks.GetChangelogUri(ParseReleaseVersion(CurrentVersionText), texts.CurrentLanguage);
            Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception exception)
        {
            DiagnosticLog.Current.Queue("whats-new", exception);
            toasts?.Show(new ToastRequest { Title = texts["About_OpenLinkFailed"], Tone = ToastTone.Error });
            return false;
        }
    }
}
