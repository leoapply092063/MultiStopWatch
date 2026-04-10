/*MainWindow.xaml.cs*/
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StopWatchVisualStudio
{
    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _stopwatchTimer = new DispatcherTimer();
        private readonly DispatcherTimer _countdownTimer = new DispatcherTimer();
        private readonly ObservableCollection<StopwatchItem> _stopwatches = new ObservableCollection<StopwatchItem>();
        private readonly ObservableCollection<TimerItem> _timers = new ObservableCollection<TimerItem>();

        private bool _isMaximized;
        private int _nextStopwatchNumber = 1;
        private int _nextTimerNumber = 1;
        private DateTime _lastStopwatchStateSaveUtc = DateTime.MinValue;

        private static readonly Regex NonDigitRegex = new Regex("[^0-9]+", RegexOptions.Compiled);
        private static readonly string StopwatchStateFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StopWatchApp",
            "stopwatches-state.json");

        private Point _stopwatchDragStartPoint;
        private Point _timerDragStartPoint;
        private StopwatchItem? _draggedStopwatch;
        private TimerItem? _draggedTimer;

        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_SIZE = 0xF000;
        private const int WMSZ_LEFT = 1;
        private const int WMSZ_RIGHT = 2;
        private const int WMSZ_TOP = 3;
        private const int WMSZ_TOPLEFT = 4;
        private const int WMSZ_TOPRIGHT = 5;
        private const int WMSZ_BOTTOM = 6;
        private const int WMSZ_BOTTOMLEFT = 7;
        private const int WMSZ_BOTTOMRIGHT = 8;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        public MainWindow()
        {
            InitializeComponent();
            StateChanged += MainWindow_StateChanged;

            StopwatchItemsControl.ItemsSource = _stopwatches;
            TimerItemsControl.ItemsSource = _timers;

            InitializeStopwatch();
            InitializeTimer();

            bool loadedFromDisk = TryLoadStopwatchState();
            if (!loadedFromDisk)
            {
                AddStopwatch();
                AddTimer();
            }

            UpdateStopwatchTimerState();
            UpdateCountdownTimerState();
            SetActiveTab("Stopwatch");
            UpdateMaximizeButtonState();
        }

        private void MainWindow_StateChanged(object? sender, EventArgs e)
        {
            UpdateMaximizeButtonState();
        }

        private void UpdateMaximizeButtonState()
        {
            _isMaximized = WindowState == WindowState.Maximized;
            // Must use MDL2 code points (same font as XAML); emoji do not exist in Segoe MDL2 Assets.
            MaximizeButton.Content = _isMaximized ? "\uE923" : "\uE922"; // ChromeRestore : ChromeMaximize
            MaximizeButton.ToolTip = _isMaximized ? "Restore" : "Maximize";
        }

        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                MaximizeButton_Click(sender, new RoutedEventArgs());
                return;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
            }
        }

        private void InitializeStopwatch()
        {
            _stopwatchTimer.Interval = TimeSpan.FromMilliseconds(10);
            _stopwatchTimer.Tick += StopwatchTimer_Tick;
        }

        private void InitializeTimer()
        {
            _countdownTimer.Interval = TimeSpan.FromMilliseconds(10);
            _countdownTimer.Tick += CountdownTimer_Tick;
        }

        private void SetActiveTab(string tab)
        {
            bool isStopwatchTab = tab == "Stopwatch";
            byte activeAlpha = 0xA0;
            byte inactiveAlpha = 0x80;

            StopwatchView.Visibility = isStopwatchTab ? Visibility.Visible : Visibility.Collapsed;
            TimerView.Visibility = isStopwatchTab ? Visibility.Collapsed : Visibility.Visible;

            StopwatchTab.Background = new SolidColorBrush(
                Color.FromArgb(isStopwatchTab ? activeAlpha : inactiveAlpha, 0x00, 0x00, 0x00));

            TimerTab.Background = new SolidColorBrush(
                Color.FromArgb(isStopwatchTab ? inactiveAlpha : activeAlpha, 0x00, 0x00, 0x00));
        }

        private void TabButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag != null)
            {
                SetActiveTab(button.Tag.ToString()!);
            }
        }

        private void AddStopwatchButton_Click(object sender, RoutedEventArgs e)
        {
            AddStopwatch();
        }

        private void AddStopwatch()
        {
            _stopwatches.Add(new StopwatchItem(_nextStopwatchNumber++));
            SaveStopwatchState();
        }

        private bool TryGetStopwatchFromSender(object sender, out StopwatchItem stopwatch)
        {
            if (sender is Button button && button.DataContext is StopwatchItem stopwatchItem)
            {
                stopwatch = stopwatchItem;
                return true;
            }

            stopwatch = null!;
            return false;
        }

        private void StopwatchStartPauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetStopwatchFromSender(sender, out StopwatchItem stopwatch))
            {
                return;
            }

            stopwatch.ToggleRunning(DateTime.Now);
            UpdateStopwatchTimerState();
            SaveStopwatchState();
        }

        private void StopwatchResetButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetStopwatchFromSender(sender, out StopwatchItem stopwatch))
            {
                return;
            }

            stopwatch.Reset();
            UpdateStopwatchTimerState();
            SaveStopwatchState();
        }

 

        private void StopwatchStartLapButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetStopwatchFromSender(sender, out StopwatchItem stopwatch))
            {
                return;
            }

            stopwatch.AddLap(DateTime.Now);
            SaveStopwatchState();
        }

        private void StopwatchRemoveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetStopwatchFromSender(sender, out StopwatchItem stopwatch))
            {
                return;
            }

            _stopwatches.Remove(stopwatch);
            UpdateStopwatchTimerState();
            SaveStopwatchState();
        }

        private void StopwatchTitleTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            SaveStopwatchState();
        }

        private void StopwatchCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border border || border.DataContext is not StopwatchItem stopwatch)
            {
                _draggedStopwatch = null;
                return;
            }

            if (IsInteractiveStopwatchChild(e.OriginalSource))
            {
                _draggedStopwatch = null;
                return;
            }

            _draggedStopwatch = stopwatch;
            _stopwatchDragStartPoint = e.GetPosition(this);
        }

        private void StopwatchCard_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _draggedStopwatch = null;
        }

        private void StopwatchCard_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed ||
                _draggedStopwatch is null ||
                sender is not Border border)
            {
                return;
            }

            Point currentPosition = e.GetPosition(this);
            if (Math.Abs(currentPosition.X - _stopwatchDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(currentPosition.Y - _stopwatchDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            DragDrop.DoDragDrop(border, new DataObject(typeof(StopwatchItem), _draggedStopwatch), DragDropEffects.Move);
            _draggedStopwatch = null;
        }

        private void StopwatchCard_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(typeof(StopwatchItem))
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void StopwatchCard_Drop(object sender, DragEventArgs e)
        {
            if (sender is not Border targetBorder ||
                targetBorder.DataContext is not StopwatchItem targetStopwatch ||
                e.Data.GetData(typeof(StopwatchItem)) is not StopwatchItem sourceStopwatch ||
                ReferenceEquals(sourceStopwatch, targetStopwatch))
            {
                return;
            }

            int sourceIndex = _stopwatches.IndexOf(sourceStopwatch);
            int targetIndex = _stopwatches.IndexOf(targetStopwatch);

            if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex)
            {
                return;
            }

            bool insertAfter = e.GetPosition(targetBorder).Y > targetBorder.ActualHeight / 2;

            _stopwatches.RemoveAt(sourceIndex);

            if (sourceIndex < targetIndex)
            {
                targetIndex--;
            }

            if (insertAfter)
            {
                targetIndex++;
            }

            targetIndex = Math.Max(0, Math.Min(targetIndex, _stopwatches.Count));
            _stopwatches.Insert(targetIndex, sourceStopwatch);

            e.Handled = true;
            SaveStopwatchState();
        }

        private static bool IsInteractiveStopwatchChild(object originalSource)
        {
            if (originalSource is not DependencyObject dependencyObject)
            {
                return false;
            }

            return FindAncestor<ButtonBase>(dependencyObject) is not null ||
                   FindAncestor<TextBoxBase>(dependencyObject) is not null ||
                   FindAncestor<ScrollBar>(dependencyObject) is not null ||
                   FindAncestor<Thumb>(dependencyObject) is not null;
        }

        private static T? FindAncestor<T>(DependencyObject? dependencyObject) where T : DependencyObject
        {
            while (dependencyObject is not null)
            {
                if (dependencyObject is T match)
                {
                    return match;
                }

                dependencyObject = VisualTreeHelper.GetParent(dependencyObject);
            }

            return null;
        }

        private bool TryLoadStopwatchState()
        {
            if (!File.Exists(StopwatchStateFilePath))
            {
                return false;
            }

            try
            {
                string json = File.ReadAllText(StopwatchStateFilePath);
                StopwatchPersistenceState? state = JsonSerializer.Deserialize<StopwatchPersistenceState>(json);

                if (state is null)
                {
                    return false;
                }

                _stopwatches.Clear();
                _timers.Clear();

                DateTime nowUtc = DateTime.UtcNow;
                DateTime savedAtUtc = NormalizeToUtc(state.SavedAtUtc, nowUtc);
                TimeSpan elapsedWhileClosed = nowUtc - savedAtUtc;

                if (elapsedWhileClosed < TimeSpan.Zero)
                {
                    elapsedWhileClosed = TimeSpan.Zero;
                }

                foreach (StopwatchPersistenceItem stopwatchState in state.Stopwatches ?? new List<StopwatchPersistenceItem>())
                {
                    TimeSpan elapsed = TimeSpan.FromMilliseconds(Math.Max(0, stopwatchState.ElapsedMilliseconds));

                    if (stopwatchState.IsRunning)
                    {
                        elapsed += elapsedWhileClosed;
                    }

                    _stopwatches.Add(StopwatchItem.FromPersistence(stopwatchState, elapsed));
                }

                foreach (TimerPersistenceItem timerState in state.Timers ?? new List<TimerPersistenceItem>())
                {
                    TimeSpan remaining = TimeSpan.FromMilliseconds(Math.Max(0, timerState.RemainingMilliseconds));
                    bool isRunning = timerState.IsRunning;

                    if (isRunning)
                    {
                        remaining -= elapsedWhileClosed;

                        if (remaining <= TimeSpan.Zero)
                        {
                            remaining = TimeSpan.Zero;
                            isRunning = false;
                        }
                    }

                    _timers.Add(TimerItem.FromPersistence(timerState, remaining, isRunning));
                }

                _nextStopwatchNumber = Math.Max(state.NextStopwatchNumber, 1);
                _nextTimerNumber = Math.Max(state.NextTimerNumber, 1);
                _lastStopwatchStateSaveUtc = nowUtc;

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static DateTime NormalizeToUtc(DateTime value, DateTime fallbackUtc)
        {
            if (value == default)
            {
                return fallbackUtc;
            }

            return value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
            };
        }

        private void SaveStopwatchState()
        {
            try
            {
                DateTime savedAtUtc = DateTime.UtcNow;

                StopwatchPersistenceState state = new StopwatchPersistenceState
                {
                    SavedAtUtc = savedAtUtc,
                    NextStopwatchNumber = _nextStopwatchNumber,
                    NextTimerNumber = _nextTimerNumber,
                    Stopwatches = _stopwatches.Select(stopwatch => stopwatch.ToPersistence()).ToList(),
                    Timers = _timers.Select(timer => timer.ToPersistence()).ToList()
                };

                string? directory = Path.GetDirectoryName(StopwatchStateFilePath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = JsonSerializer.Serialize(state, new JsonSerializerOptions
                {
                    WriteIndented = true
                });

                File.WriteAllText(StopwatchStateFilePath, json);
                _lastStopwatchStateSaveUtc = savedAtUtc;
            }
            catch
            {
            }
        }

        private void SaveStopwatchStateIfDue(TimeSpan interval)
        {
            DateTime nowUtc = DateTime.UtcNow;
            if (nowUtc - _lastStopwatchStateSaveUtc < interval)
            {
                return;
            }

            SaveStopwatchState();
        }

        private void UpdateStopwatchTimerState()
        {
            if (_stopwatches.Any(stopwatch => stopwatch.IsRunning))
            {
                if (!_stopwatchTimer.IsEnabled)
                {
                    _stopwatchTimer.Start();
                }

                return;
            }

            _stopwatchTimer.Stop();
        }

        private void StopwatchTimer_Tick(object? sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            bool anyRunning = false;

            foreach (StopwatchItem stopwatch in _stopwatches)
            {
                if (!stopwatch.IsRunning)
                {
                    continue;
                }

                stopwatch.Tick(now);
                anyRunning = true;
            }

            if (anyRunning)
            {
                SaveStopwatchStateIfDue(TimeSpan.FromSeconds(1));
                return;
            }

            _stopwatchTimer.Stop();
        }

        private void AddTimerButton_Click(object sender, RoutedEventArgs e)
        {
            AddTimer();
        }

        private void AddTimer()
        {
            _timers.Add(new TimerItem(_nextTimerNumber++));
            SaveStopwatchState();
        }

        private static bool TryGetTimerFromSender(object sender, out TimerItem timer)
        {
            if (sender is Button button && button.DataContext is TimerItem timerItem)
            {
                timer = timerItem;
                return true;
            }

            timer = null!;
            return false;
        }

        private void TimerStartStopButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetTimerFromSender(sender, out TimerItem timer))
            {
                return;
            }

            if (!timer.ToggleStartPause(DateTime.UtcNow))
            {
                MessageBox.Show("Please enter a valid time.", "Invalid Input", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            UpdateCountdownTimerState();
            SaveStopwatchState();
        }

        private void TimerResetButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetTimerFromSender(sender, out TimerItem timer))
            {
                return;
            }

            timer.Reset();
            UpdateCountdownTimerState();
            SaveStopwatchState();
        }

        private void TimerRemoveButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetTimerFromSender(sender, out TimerItem timer))
            {
                return;
            }

            _timers.Remove(timer);
            UpdateCountdownTimerState();
            SaveStopwatchState();
        }

        private void TimerRemovedButton_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetTimerFromSender(sender, out TimerItem timer))
            {
                return;
            }

            _timers.Remove(timer);
            UpdateCountdownTimerState();
            SaveStopwatchState();
        }

        private void TimerTitleTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            SaveStopwatchState();
        }

        private void TimerTitleTExtBox_LostFocus(object sender, RoutedEventArgs e)
        {
            TimerTitleTextBox_LostFocus(sender, e);
        }

        private void TimerInput_GotFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox textBox)
            {
                textBox.Dispatcher.BeginInvoke(
                    DispatcherPriority.Input,
                    new Action(textBox.SelectAll));
            }
        }

        private void TimerInput_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not TextBox textBox)
            {
                return;
            }

            if (!textBox.IsKeyboardFocusWithin)
            {
                textBox.Focus();
            }

            textBox.SelectAll();
            e.Handled = true;
        }

        private void TimerCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not Border border || border.DataContext is not TimerItem timer)
            {
                _draggedTimer = null;
                return;
            }

            if (IsInteractiveStopwatchChild(e.OriginalSource))
            {
                _draggedTimer = null;
                return;
            }

            _draggedTimer = timer;
            _timerDragStartPoint = e.GetPosition(this);
        }

        private void TimerCard_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _draggedTimer = null;
        }

        private void TimerCard_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed ||
                _draggedTimer is null ||
                sender is not Border border)
            {
                return;
            }

            Point currentPosition = e.GetPosition(this);
            if (Math.Abs(currentPosition.X - _timerDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(currentPosition.Y - _timerDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            DragDrop.DoDragDrop(border, new DataObject(typeof(TimerItem), _draggedTimer), DragDropEffects.Move);
            _draggedTimer = null;
        }

        private void TimerCard_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(typeof(TimerItem))
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void TimerCard_Drop(object sender, DragEventArgs e)
        {
            if (sender is not Border targetBorder ||
                targetBorder.DataContext is not TimerItem targetTimer ||
                e.Data.GetData(typeof(TimerItem)) is not TimerItem sourceTimer ||
                ReferenceEquals(sourceTimer, targetTimer))
            {
                return;
            }

            int sourceIndex = _timers.IndexOf(sourceTimer);
            int targetIndex = _timers.IndexOf(targetTimer);

            if (sourceIndex < 0 || targetIndex < 0 || sourceIndex == targetIndex)
            {
                return;
            }

            bool insertAfter = e.GetPosition(targetBorder).Y > targetBorder.ActualHeight / 2;

            _timers.RemoveAt(sourceIndex);

            if (sourceIndex < targetIndex)
            {
                targetIndex--;
            }

            if (insertAfter)
            {
                targetIndex++;
            }

            targetIndex = Math.Max(0, Math.Min(targetIndex, _timers.Count));
            _timers.Insert(targetIndex, sourceTimer);

            e.Handled = true;
            SaveStopwatchState();
        }

        private void UpdateCountdownTimerState()
        {
            if (_timers.Any(timer => timer.IsRunning))
            {
                if (!_countdownTimer.IsEnabled)
                {
                    _countdownTimer.Start();
                }

                return;
            }

            _countdownTimer.Stop();
        }

        private void CountdownTimer_Tick(object? sender, EventArgs e)
        {
            DateTime nowUtc = DateTime.UtcNow;
            bool anyRunning = false;
            List<string> finishedTimers = new List<string>();

            foreach (TimerItem timer in _timers)
            {
                bool didFinish = timer.Tick(nowUtc);

                if (timer.IsRunning)
                {
                    anyRunning = true;
                }

                if (didFinish)
                {
                    finishedTimers.Add(timer.Title);
                }
            }

            if (finishedTimers.Count > 0)
            {
                foreach (string finishedTitle in finishedTimers)
                {
                    MessageBox.Show($"{finishedTitle} finished!", "Timer", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                System.Media.SystemSounds.Asterisk.Play();
            }

            if (anyRunning)
            {
                SaveStopwatchStateIfDue(TimeSpan.FromSeconds(1));
                return;
            }

            _countdownTimer.Stop();
            SaveStopwatchState();
        }

        private static string FormatTime(TimeSpan time, bool includeMilliseconds)
        {
            if (includeMilliseconds)
            {
                return string.Format(
                    "{0:00}:{1:00}:{2:00}.{3:00}",
                    (int)time.TotalHours,
                    time.Minutes,
                    time.Seconds,
                    time.Milliseconds / 10);
            }

            return string.Format(
                "{0:00}:{1:00}:{2:00}",
                (int)time.TotalHours,
                time.Minutes,
                time.Seconds);
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;

            UpdateMaximizeButtonState();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            SaveStopwatchState();
            base.OnClosing(e);
        }

        private void NumberValidationTextBox(object sender, TextCompositionEventArgs e)
        {
            e.Handled = NonDigitRegex.IsMatch(e.Text);
        }

        private void ResizeTop_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_TOP);
            }
        }

        private void ResizeBottom_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_BOTTOM);
            }
        }

        private void ResizeLeft_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_LEFT);
            }
        }

        private void ResizeRight_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_RIGHT);
            }
        }

        private void ResizeTopLeft_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_TOPLEFT);
            }
        }

        private void ResizeTopRight_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_TOPRIGHT);
            }
        }

        private void ResizeBottomLeft_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_BOTTOMLEFT);
            }
        }

        private void ResizeBottomRight_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                ResizeWindow(WMSZ_BOTTOMRIGHT);
            }
        }

        private void ResizeWindow(int direction)
        {
            ReleaseCapture();
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            SendMessage(hwnd, WM_SYSCOMMAND, (IntPtr)(SC_SIZE | direction), IntPtr.Zero);
        }

        private sealed class StopwatchItem : INotifyPropertyChanged
        {
            private string _title;
            private DateTime _startTime;
            private TimeSpan _elapsedTime;
            private bool _isRunning;
            private int _lapCount;

            public StopwatchItem(int number)
            {
                _title = $"Stopwatch {number}";
            }

            private StopwatchItem(string title, TimeSpan elapsedTime, bool isRunning, List<string> laps)
            {
                _title = string.IsNullOrWhiteSpace(title) ? "Stopwatch" : title;
                _elapsedTime = elapsedTime < TimeSpan.Zero ? TimeSpan.Zero : elapsedTime;
                _isRunning = isRunning;

                foreach (string lap in laps)
                {
                    Laps.Add(lap);
                }

                _lapCount = Laps.Count;

                if (_isRunning)
                {
                    _startTime = DateTime.Now - _elapsedTime;
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;

            public string Title
            {
                get => _title;
                set
                {
                    string newValue = value ?? string.Empty;
                    if (_title == newValue)
                    {
                        return;
                    }

                    _title = newValue;
                    OnPropertyChanged();
                }
            }

            public string DisplayText => FormatTime(_elapsedTime, true);
            public string StartPauseText => _isRunning ? "Pause" : "Start";
            public bool IsRunning => _isRunning;
            public ObservableCollection<string> Laps { get; } = new ObservableCollection<string>();

            public static StopwatchItem FromPersistence(StopwatchPersistenceItem state, TimeSpan restoredElapsed)
            {
                return new StopwatchItem(
                    state.Title,
                    restoredElapsed,
                    state.IsRunning,
                    state.Laps ?? new List<string>());
            }

            public StopwatchPersistenceItem ToPersistence()
            {
                TimeSpan currentElapsed = _isRunning ? DateTime.Now - _startTime : _elapsedTime;

                if (currentElapsed < TimeSpan.Zero)
                {
                    currentElapsed = TimeSpan.Zero;
                }

                return new StopwatchPersistenceItem
                {
                    Title = _title,
                    IsRunning = _isRunning,
                    ElapsedMilliseconds = currentElapsed.TotalMilliseconds,
                    Laps = Laps.ToList()
                };
            }

            public void ToggleRunning(DateTime now)
            {
                if (!_isRunning)
                {
                    _startTime = now - _elapsedTime;
                    _isRunning = true;
                }
                else
                {
                    _elapsedTime = now - _startTime;
                    _isRunning = false;
                }

                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(StartPauseText));
            }

            public void Reset()
            {
                _isRunning = false;
                _elapsedTime = TimeSpan.Zero;
                _lapCount = 0;
                Laps.Clear();

                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(StartPauseText));
            }

            public void AddLap(DateTime now)
            {
                if (!_isRunning)
                {
                    return;
                }

                _elapsedTime = now - _startTime;
                _lapCount++;
                Laps.Add($"Lap {_lapCount}: {FormatTime(_elapsedTime, true)}");
                OnPropertyChanged(nameof(DisplayText));
            }

            public void Tick(DateTime now)
            {
                if (!_isRunning)
                {
                    return;
                }

                _elapsedTime = now - _startTime;
                OnPropertyChanged(nameof(DisplayText));
            }

            private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        private sealed class TimerItem : INotifyPropertyChanged
        {
            private string _title;
            private DateTime _targetEndUtc;
            private TimeSpan _remainingTime;
            private bool _isRunning;
            private string _hoursText = "00";
            private string _minutesText = "00";
            private string _secondsText = "00";

            public TimerItem(int number)
            {
                _title = $"Timer {number}";
            }

            private TimerItem(string title, TimeSpan remainingTime, bool isRunning)
            {
                _title = string.IsNullOrWhiteSpace(title) ? "Timer" : title;
                _remainingTime = remainingTime < TimeSpan.Zero ? TimeSpan.Zero : remainingTime;
                _isRunning = isRunning;

                if (_isRunning)
                {
                    _targetEndUtc = DateTime.UtcNow + _remainingTime;
                }
                else
                {
                    SyncInputFromRemaining();
                }
            }

            public event PropertyChangedEventHandler? PropertyChanged;

            public string Title
            {
                get => _title;
                set
                {
                    string newValue = value ?? string.Empty;
                    if (_title == newValue)
                    {
                        return;
                    }

                    _title = newValue;
                    OnPropertyChanged();
                }
            }

            public string DisplayText => FormatTime(_remainingTime, false);
            public string StartPauseText => _isRunning ? "Pause" : "Start";
            public bool IsRunning => _isRunning;
            public bool IsInputEnabled => !_isRunning;

            public string HoursText
            {
                get => _hoursText;
                set
                {
                    string newValue = value ?? string.Empty;
                    if (_hoursText == newValue)
                    {
                        return;
                    }

                    _hoursText = newValue;
                    OnPropertyChanged();
                }
            }

            public string MinutesText
            {
                get => _minutesText;
                set
                {
                    string newValue = value ?? string.Empty;
                    if (_minutesText == newValue)
                    {
                        return;
                    }

                    _minutesText = newValue;
                    OnPropertyChanged();
                }
            }

            public string SecondsText
            {
                get => _secondsText;
                set
                {
                    string newValue = value ?? string.Empty;
                    if (_secondsText == newValue)
                    {
                        return;
                    }

                    _secondsText = newValue;
                    OnPropertyChanged();
                }
            }

            public static TimerItem FromPersistence(TimerPersistenceItem state, TimeSpan restoredRemaining, bool isRunning)
            {
                return new TimerItem(
                    state.Title,
                    restoredRemaining,
                    isRunning);
            }

            public TimerPersistenceItem ToPersistence()
            {
                TimeSpan currentRemaining = _isRunning
                    ? GetCurrentRemaining(DateTime.UtcNow)
                    : _remainingTime;

                return new TimerPersistenceItem
                {
                    Title = _title,
                    IsRunning = _isRunning,
                    RemainingMilliseconds = currentRemaining.TotalMilliseconds
                };
            }

            public bool ToggleStartPause(DateTime nowUtc)
            {
                if (!_isRunning)
                {
                    if (!TryParseInputDuration(out TimeSpan duration) || duration <= TimeSpan.Zero)
                    {
                        return false;
                    }

                    _remainingTime = duration;
                    _targetEndUtc = nowUtc + _remainingTime;
                    _isRunning = true;
                    OnPropertyChanged(nameof(DisplayText));
                }
                else
                {
                    _remainingTime = GetCurrentRemaining(nowUtc);
                    _isRunning = false;
                    SyncInputFromRemaining();
                    OnPropertyChanged(nameof(DisplayText));
                }

                OnPropertyChanged(nameof(StartPauseText));
                OnPropertyChanged(nameof(IsInputEnabled));
                return true;
            }

            public void Reset()
            {
                _isRunning = false;
                _remainingTime = TimeSpan.Zero;
                SyncInputFromRemaining();

                OnPropertyChanged(nameof(DisplayText));
                OnPropertyChanged(nameof(IsInputEnabled));
                OnPropertyChanged(nameof(StartPauseText));
            }

            public bool Tick(DateTime nowUtc)
            {
                if (!_isRunning)
                {
                    return false;
                }

                _remainingTime = GetCurrentRemaining(nowUtc);

                if (_remainingTime <= TimeSpan.Zero)
                {
                    _remainingTime = TimeSpan.Zero;
                    _isRunning = false;
                    SyncInputFromRemaining();

                    OnPropertyChanged(nameof(DisplayText));
                    OnPropertyChanged(nameof(StartPauseText));
                    OnPropertyChanged(nameof(IsInputEnabled));

                    return true;
                }

                OnPropertyChanged(nameof(DisplayText));
                return false;
            }

            private TimeSpan GetCurrentRemaining(DateTime nowUtc)
            {
                TimeSpan remaining = _targetEndUtc - nowUtc;
                return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
            }

            private bool TryParseInputDuration(out TimeSpan duration)
            {
                duration = TimeSpan.Zero;

                if (!int.TryParse(HoursText, out int hours) ||
                    !int.TryParse(MinutesText, out int minutes) ||
                    !int.TryParse(SecondsText, out int seconds))
                {
                    return false;
                }

                if (hours < 0 || hours >= 100 ||
                    minutes < 0 || minutes >= 60 ||
                    seconds < 0 || seconds >= 60)
                {
                    return false;
                }

                duration = new TimeSpan(hours, minutes, seconds);
                return true;
            }

            private void SyncInputFromRemaining()
            {
                HoursText = ((int)_remainingTime.TotalHours).ToString("00");
                MinutesText = _remainingTime.Minutes.ToString("00");
                SecondsText = _remainingTime.Seconds.ToString("00");
            }

            private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        private sealed class StopwatchPersistenceState
        {
            public DateTime SavedAtUtc { get; set; }
            public int NextStopwatchNumber { get; set; } = 1;
            public int NextTimerNumber { get; set; } = 1;
            public List<StopwatchPersistenceItem>? Stopwatches { get; set; } = new List<StopwatchPersistenceItem>();
            public List<TimerPersistenceItem>? Timers { get; set; } = new List<TimerPersistenceItem>();
        }

        private sealed class StopwatchPersistenceItem
        {
            public string Title { get; set; } = string.Empty;
            public bool IsRunning { get; set; }
            public double ElapsedMilliseconds { get; set; }
            public List<string>? Laps { get; set; } = new List<string>();
        }

        private sealed class TimerPersistenceItem
        {
            public string Title { get; set; } = string.Empty;
            public bool IsRunning { get; set; }
            public double RemainingMilliseconds { get; set; }
        }
    }
}