using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SHADOW.Desktop;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<string> _activeCoreAnimations = [];
    private CpuTimes? _previousCpu;
    private AdaptivePerformanceProfile? _adaptiveProfile;
    private SoulProfile _activeSoulProfile = new SoulProfile(
        "default-shadow", "SHADOW", "", "", "", "Minimal dark holographic assistant", "default");


    public MainWindow()
    {
        InitializeComponent();
        AppLog.Info("app.started");
        RefreshProviderStatus();
        RefreshActiveSoulProfile();
        _monitorTimer.Tick += (_, _) => RefreshSystemMetrics();
        AssistantRuntime.StateChanged += AssistantRuntime_StateChanged;
        Loaded += (_, _) =>
        {
            ConfigureAdaptivePerformance();
            ApplyAssistantState(AssistantRuntime.Current);
            RefreshSystemMetrics();
            _monitorTimer.Start();
        };
        Closed += (_, _) =>
        {
            _monitorTimer.Stop();
            AssistantRuntime.StateChanged -= AssistantRuntime_StateChanged;
            StopCoreAnimations();
        };
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var showNavigation = MainWindowLayoutPolicy.ShouldShowNavigation(ActualWidth);
        var showContext = MainWindowLayoutPolicy.ShouldShowContextPanel(ActualWidth);

        NavigationPanel.Visibility = showNavigation ? Visibility.Visible : Visibility.Collapsed;
        NavigationColumn.Width = showNavigation ? new GridLength(218) : new GridLength(0);
        ContextPanel.Visibility = showContext ? Visibility.Visible : Visibility.Collapsed;
        ContextColumn.Width = showContext ? new GridLength(278) : new GridLength(0);
    }

    private void DashboardCommandInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            return;

        e.Handled = true;
        var command = DashboardCommandInput.Text.Trim();
        if (command.Length == 0)
            return;

        DashboardCommandInput.Clear();
        FooterStatus.Text = "Opening SHADOW task session…";
        var chat = new ChatWindow { Owner = this, InitialPrompt = command };
        chat.ShowDialog();
        FooterStatus.Text = "Task session closed. You can give SHADOW another command.";
        DashboardCommandInput.Focus();
    }

    private void AssistantRuntime_StateChanged(AssistantRuntimeState state)
    {
        if (Dispatcher.CheckAccess())
            ApplyAssistantState(state);
        else
            Dispatcher.BeginInvoke(new Action(() => ApplyAssistantState(state)));
    }

    private void ApplyAssistantState(AssistantRuntimeState state)
    {
        if (!IsLoaded)
            return;

        StopCoreAnimations();

        var (label, color) = state switch
        {
            AssistantRuntimeState.Listening => ("LISTENING", Color.FromRgb(92, 238, 190)),
            AssistantRuntimeState.Thinking => ("THINKING", Color.FromRgb(99, 190, 255)),
            AssistantRuntimeState.Speaking => ("SPEAKING", Color.FromRgb(177, 145, 255)),
            AssistantRuntimeState.Working => ("WORKING", Color.FromRgb(255, 190, 100)),
            AssistantRuntimeState.Error => ("ATTENTION", Color.FromRgb(255, 112, 126)),
            _ => ("IDLE", Color.FromRgb(123, 215, 255))
        };

        if (state == AssistantRuntimeState.Idle)
            color = AvatarAppearancePolicy.ResolveAccent(_activeSoulProfile.AvatarStyle);
        var accent = new SolidColorBrush(color);
        var glow = new SolidColorBrush(Color.FromArgb(105, color.R, color.G, color.B));
        OuterRing.Stroke = accent;
        MiddleOuterRing.Stroke = accent;
        MiddleRing.Stroke = accent;
        CoreOrb.Stroke = accent;
        OuterGlow.Fill = glow;
        CoreStateText.Text = label;
        CoreStateText.Foreground = accent;
        CoreStatusText.Text = state switch
        {
            AssistantRuntimeState.Idle => "IDLE / STANDBY",
            AssistantRuntimeState.Listening => "MICROPHONE ACTIVE",
            AssistantRuntimeState.Thinking => "PROCESSING REQUEST",
            AssistantRuntimeState.Speaking => "VOICE OUTPUT",
            AssistantRuntimeState.Working => "EXECUTING TASK",
            _ => "CHECK REQUIRED"
        };
        CoreStatusText.Foreground = accent;

        switch (state)
        {
            case AssistantRuntimeState.Idle:
                StartCoreAnimation("OuterPulse", 0.42);
                StartCoreAnimation("CorePulse", 0.45);
                break;
            case AssistantRuntimeState.Listening:
                StartCoreAnimation("OuterPulse", 0.8);
                StartCoreAnimation("MiddlePulse", 1.2);
                break;
            case AssistantRuntimeState.Thinking:
                StartCoreAnimation("MiddlePulse", 1.45);
                StartCoreAnimation("CorePulse", 1.35);
                break;
            case AssistantRuntimeState.Speaking:
                StartCoreAnimation("OuterPulse", 1.35);
                StartCoreAnimation("CorePulse", 1.2);
                break;
            case AssistantRuntimeState.Working:
                StartCoreAnimation("OuterPulse", 0.7);
                StartCoreAnimation("MiddlePulse", 0.85);
                StartCoreAnimation("CorePulse", 1.1);
                break;
            case AssistantRuntimeState.Error:
                OuterGlow.Opacity = 0.9;
                break;
        }
    }

    private void StartCoreAnimation(string resourceKey, double speed)
    {
        if (_adaptiveProfile?.EnableAmbientAnimations == false ||
            FindResource(resourceKey) is not Storyboard storyboard ||
            !_activeCoreAnimations.Add(resourceKey))
            return;
        storyboard.Begin(this, true);
        storyboard.SetSpeedRatio(this, speed);
    }

    private void StopCoreAnimations()
    {
        foreach (var key in new[] { "OuterPulse", "MiddlePulse", "CorePulse" })
        {
            if (_activeCoreAnimations.Remove(key) &&
                TryFindResource(key) is Storyboard storyboard)
                storyboard.Stop(this);
        }
    }

    private void RefreshActiveSoulProfile()
    {
        try
        {
            _activeSoulProfile = new SoulProfileStore().GetActiveProfile();
            ActiveSoulName.Text = _activeSoulProfile.Name.ToUpperInvariant();
            ActiveSoulAppearance.Text = string.IsNullOrWhiteSpace(_activeSoulProfile.AvatarStyle)
                ? "CUSTOM AVATAR"
                : _activeSoulProfile.AvatarStyle.Trim().ToUpperInvariant();
            ApplyAssistantState(AssistantRuntime.Current);
        }
        catch (Exception ex)
        {
            AppLog.Error("dashboard.soul_profile.failed", ex);
            ActiveSoulName.Text = "SHADOW";
            ActiveSoulAppearance.Text = "DEFAULT AVATAR";
        }
    }

    private void RefreshProviderStatus()
    {
        try
        {
            var savedKey = WindowsCredentialStore.Read();
            var environmentKey = Environment.GetEnvironmentVariable("SHADOW_API_KEY");
            var configured = !string.IsNullOrWhiteSpace(savedKey) || !string.IsNullOrWhiteSpace(environmentKey);
            ProviderStatus.Text = configured ? "AI provider: configured" : "AI provider: not configured";
        }
        catch (Exception ex)
        {
            AppLog.Error("dashboard.provider_status.failed", ex);
            ProviderStatus.Text = "AI provider: status unavailable";
        }
    }

    private void ConfigureAdaptivePerformance()
    {
        try
        {
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            var totalMemory = GlobalMemoryStatusEx(ref memory)
                ? checked((long)memory.TotalPhysical)
                : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

            if (totalMemory <= 0)
                totalMemory = 4L * 1024 * 1024 * 1024;

            _adaptiveProfile = AdaptivePerformancePolicy.Create(totalMemory, Environment.ProcessorCount);
            _monitorTimer.Interval = _adaptiveProfile.MetricsRefreshInterval;
            if (!_adaptiveProfile.EnableAmbientAnimations)
                StopCoreAnimations();

            PerformanceModeText.Text = $"{_adaptiveProfile.DisplayName} · {totalMemory / 1024d / 1024d / 1024d:0.#} GB RAM · {Environment.ProcessorCount} logical CPUs";
            AppLog.Info("performance.profile.selected", $"{_adaptiveProfile.Tier}; RAM={totalMemory}; CPUs={Environment.ProcessorCount}");
        }
        catch (Exception ex)
        {
            _adaptiveProfile = AdaptivePerformancePolicy.Create(4L * 1024 * 1024 * 1024, Math.Max(1, Environment.ProcessorCount));
            _monitorTimer.Interval = _adaptiveProfile.MetricsRefreshInterval;
            StopCoreAnimations();
            PerformanceModeText.Text = "Efficiency mode · hardware detection limited";
            AppLog.Warning("performance.profile.detection_failed", ex);
        }
    }

    private void RefreshSystemMetrics()
    {
        try
        {
            if (GetSystemTimes(out var idle, out var kernel, out var user))
            {
                var current = new CpuTimes(ToUInt64(idle), ToUInt64(kernel), ToUInt64(user));
                if (_previousCpu is { } previous)
                {
                    var idleDelta = current.Idle - previous.Idle;
                    var totalDelta = (current.Kernel - previous.Kernel) + (current.User - previous.User);
                    if (totalDelta > 0)
                    {
                        var usage = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
                        CpuValue.Text = $"{usage:0}%";
                    }
                }
                _previousCpu = current;
            }

            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            if (GlobalMemoryStatusEx(ref memory))
            {
                var used = memory.TotalPhysical - memory.AvailablePhysical;
                MemoryValue.Text = $"{used / 1024d / 1024d / 1024d:0.0} / {memory.TotalPhysical / 1024d / 1024d / 1024d:0.0} GB";
            }

            var online = NetworkInterface.GetIsNetworkAvailable();
            NetworkValue.Text = online ? "Online" : "Offline";
            NetworkValue.Foreground = online
                ? new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#6DE2B2"))
                : new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E7A1A1"));
        }
        catch (Exception ex)
        {
            AppLog.Warning("dashboard.system_metrics.failed", ex);
        }
    }

    private static ulong ToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME time) =>
        ((ulong)(uint)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;

    private sealed record CpuTimes(ulong Idle, ulong Kernel, ulong User);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out System.Runtime.InteropServices.ComTypes.FILETIME idle,
        out System.Runtime.InteropServices.ComTypes.FILETIME kernel,
        out System.Runtime.InteropServices.ComTypes.FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string destination)
            return;

        if (destination == "Files")
        {
            var files = new FilesWindow { Owner = this };
            files.ShowDialog();
            FooterStatus.Text = "Files window closed. File search and previews are local and read-only.";
            return;
        }

        if (destination == "Voice")
        {
            var voice = new VoiceWindow { Owner = this };
            voice.ShowDialog();
            FooterStatus.Text = "Voice tools closed. Speech recognition runs locally on this PC.";
            return;
        }

        if (destination == "AI Chat")
        {
            var chat = new ChatWindow { Owner = this };
            chat.ShowDialog();
            FooterStatus.Text = "AI Chat closed. Conversation history is saved locally on this PC.";
            return;
        }

        if (destination == "Soul")
        {
            var soulStudio = new SoulStudioWindow { Owner = this };
            soulStudio.ShowDialog();
            var activeProfile = new SoulProfileStore().GetActiveProfile();
            RefreshActiveSoulProfile();
            FooterStatus.Text = $"Active character: {activeProfile.Name}. New AI chats use its profile.";
            return;
        }

        if (destination == "Settings")
        {
            var settings = new SettingsWindow { Owner = this };
            settings.ShowDialog();
            RefreshProviderStatus();
            FooterStatus.Text = "Provider settings checked. Open AI Chat to use them.";
            return;
        }

        if (destination == "Audit Log")
        {
            var auditLog = new AuditLogWindow { Owner = this };
            auditLog.ShowDialog();
            FooterStatus.Text = "Audit history closed. The local security log is read-only.";
            return;
        }

        if (destination == "Memory")
        {
            var memory = new MemoryWindow { Owner = this };
            memory.ShowDialog();
            FooterStatus.Text = "Memory manager closed. Your saved items remain local to this PC.";
            return;
        }

        if (destination == "Courses")
        {
            var courses = new CourseLibraryWindow { Owner = this };
            courses.ShowDialog();
            FooterStatus.Text = "Course library closed. Course checkpoints and lesson excerpts are stored locally.";
            return;
        }

        if (destination == "Skills")
        {
            var skills = new SkillLibraryWindow { Owner = this };
            skills.ShowDialog();
            FooterStatus.Text = "Learned skills reviewed. Saved procedural knowledge remains local to this PC.";
            return;
        }

        if (destination == "Computer Control")
        {
            var control = new ComputerControlWindow { Owner = this };
            control.ShowDialog();
            FooterStatus.Text = "Protected computer control closed. Confirmed actions are recorded locally.";
            return;
        }

        PageTitle.Text = destination.ToUpperInvariant();
        FooterStatus.Text = "SHADOW desktop foundation is running.";
    }
}

internal static class MainWindowLayoutPolicy
{
    public const double NavigationBreakpoint = 1020;
    public const double ContextPanelBreakpoint = 1220;

    public static bool ShouldShowNavigation(double width) => width >= NavigationBreakpoint;
    public static bool ShouldShowContextPanel(double width) => width >= ContextPanelBreakpoint;
}

internal enum AssistantRuntimeState
{
    Idle,
    Listening,
    Thinking,
    Speaking,
    Working,
    Error
}

internal static class AssistantRuntime
{
    private static readonly object Sync = new();
    private static AssistantRuntimeState _current = AssistantRuntimeState.Idle;

    public static event Action<AssistantRuntimeState>? StateChanged;

    public static AssistantRuntimeState Current
    {
        get { lock (Sync) return _current; }
    }

    public static void SetState(AssistantRuntimeState state)
    {
        lock (Sync)
        {
            if (_current == state)
                return;
            _current = state;
        }

        StateChanged?.Invoke(state);
    }
}
