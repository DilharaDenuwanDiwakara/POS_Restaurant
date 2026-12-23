using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Configuration;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PointOfSale.UI.ViewModels.Security;

namespace PointOfSale.UI.Views.Security
{
    /// <summary>
    /// Interaction logic for LoginView.xaml
    /// </summary>
    public partial class LoginView : Window
    {
        private bool _syncingPassword;

        // app.config  <add key="LoginAnimations" value="true|false"/>  (missing / invalid = true).
        // false = still image only: no video, no floating shapes, no entrance animation.
        private readonly bool _animationsEnabled;
        private readonly List<Storyboard> _runningStoryboards = new List<Storyboard>();
        private bool _videoPlaying;
        private MediaClock _videoClock;
        private DispatcherTimer _firstFrameTimer;

        public LoginView()
        {
            InitializeComponent();

            _animationsEnabled = ReadAnimationsSetting();

            GreetingText.Text = BuildGreeting(DateTime.Now) + ". Sign in to continue.";
            DataContextChanged += OnDataContextChanged;
            VideoHost.SizeChanged += (s, e) => ClipVideoToPanel();
            StateChanged += OnWindowStateChanged;

            if (_animationsEnabled)
                PrepareEntrance();
            else
                FoodLayer.Visibility = Visibility.Collapsed;

            Loaded += (s, e) =>
            {
                LoadHeroPhoto();
                if (_animationsEnabled)
                {
                    StartVideo();
                    BuildFoodShapes();
                    StartEntrance();
                }

                UsernameTextBox.Focus();
                UpdateCapsLockWarning(Keyboard.FocusedElement);
            };
        }

        protected override void OnClosed(EventArgs e)
        {
            StopVideo();
            foreach (var storyboard in _runningStoryboards)
                storyboard.Remove(this);
            _runningStoryboards.Clear();

            base.OnClosed(e);
        }

        private static bool ReadAnimationsSetting()
        {
            var raw = ConfigurationManager.AppSettings["LoginAnimations"];
            return !bool.TryParse(raw, out var enabled) || enabled;
        }

        #region Video background

        private void StartVideo()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "login-bg.mp4");
            if (!File.Exists(path)) return; // still image stays

            try
            {
                VideoHost.Visibility = Visibility.Visible;
                ClipVideoToPanel();

                // A repeating MediaTimeline loops seamlessly. Restarting from MediaEnded leaves a gap in which the
                // video element draws black (the "black box" flash at every loop on slower machines).
                var timeline = new MediaTimeline(new Uri(path, UriKind.Absolute)) { RepeatBehavior = RepeatBehavior.Forever };
                _videoClock = timeline.CreateClock();
                LoginVideo.Clock = _videoClock;
                _videoPlaying = true;
            }
            catch
            {
                HideVideo();
            }
        }

        // Rounded on the left only: the rectangle is made 16px too wide so its right-hand corners fall outside the panel.
        private void ClipVideoToPanel()
        {
            if (VideoHost.ActualWidth <= 0 || VideoHost.ActualHeight <= 0) return;
            VideoHost.Clip = new RectangleGeometry(new Rect(0, 0, VideoHost.ActualWidth + 16, VideoHost.ActualHeight), 16, 16);
        }

        // "Opened" fires before the first frame is on screen - fading in right away would reveal black.
        // Wait until the clock has actually advanced (or 2 s at most), then fade the video in.
        private void LoginVideo_MediaOpened(object sender, RoutedEventArgs e)
        {
            _firstFrameTimer?.Stop();
            var waited = TimeSpan.Zero;
            _firstFrameTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _firstFrameTimer.Tick += (s, args) =>
            {
                waited += _firstFrameTimer.Interval;
                var playing = _videoClock != null && _videoClock.CurrentTime.HasValue
                              && _videoClock.CurrentTime.Value >= TimeSpan.FromMilliseconds(250);
                if (!playing && waited < TimeSpan.FromSeconds(2)) return;

                _firstFrameTimer.Stop();
                FadeInVideo();
            };
            _firstFrameTimer.Start();
        }

        private void FadeInVideo()
        {
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(500));
            var storyboard = new Storyboard();
            Storyboard.SetTarget(fade, VideoHost);
            Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));
            storyboard.Children.Add(fade);
            storyboard.FillBehavior = FillBehavior.HoldEnd;
            storyboard.Begin();
        }

        private void LoginVideo_MediaFailed(object sender, ExceptionRoutedEventArgs e)
        {
            HideVideo(); // the still image underneath simply stays
        }

        private void HideVideo()
        {
            StopVideo();
            VideoHost.Visibility = Visibility.Collapsed;
        }

        private void StopVideo()
        {
            _videoPlaying = false;
            _firstFrameTimer?.Stop();
            try
            {
                _videoClock?.Controller?.Stop();
                LoginVideo.Clock = null;
                LoginVideo.Close();
                LoginVideo.Source = null;
            }
            catch
            {
                // already closed
            }
            _videoClock = null;
        }

        // Nothing animates while the window is minimised.
        private void OnWindowStateChanged(object sender, EventArgs e)
        {
            var minimised = WindowState == WindowState.Minimized;

            if (_videoPlaying && _videoClock?.Controller != null)
            {
                if (minimised) _videoClock.Controller.Pause();
                else _videoClock.Controller.Resume();
            }

            foreach (var storyboard in _runningStoryboards)
            {
                try
                {
                    if (minimised) storyboard.Pause(this);
                    else storyboard.Resume(this);
                }
                catch (InvalidOperationException)
                {
                    // storyboard already removed
                }
            }
        }

        #endregion

        #region Entrance + floating food shapes (Storyboards animate only Opacity and RenderTransform)

        private UIElement[] EntranceElements => new UIElement[] { AccentDivider, HeadlineText, DescriptionText, ProfilePanel };

        // Hidden before the first frame so nothing flashes before its turn.
        private void PrepareEntrance()
        {
            foreach (var element in EntranceElements)
            {
                element.Opacity = 0;
                element.RenderTransform = new TranslateTransform();
            }
        }

        private void StartEntrance()
        {
            var elements = EntranceElements;
            for (var i = 0; i < elements.Length; i++)
            {
                var begin = TimeSpan.FromMilliseconds(250 + i * 170);

                var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(450))
                {
                    BeginTime = begin,
                    FillBehavior = FillBehavior.HoldEnd
                };
                Storyboard.SetTarget(fade, elements[i]);
                Storyboard.SetTargetProperty(fade, new PropertyPath(OpacityProperty));

                var slide = new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(520))
                {
                    BeginTime = begin,
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                Storyboard.SetTarget(slide, elements[i]);
                Storyboard.SetTargetProperty(slide, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.Y)"));

                var storyboard = new Storyboard();
                storyboard.Children.Add(fade);
                storyboard.Children.Add(slide);
                storyboard.Begin(this, true);
                _runningStoryboards.Add(storyboard);
            }
        }

        // key, left, top, size, start angle, float amplitude (px), float seconds, rotate +/- degrees, rotate seconds
        private static readonly object[][] FoodShapes =
        {
            new object[] { "Login.Shape.Tomato", 36.0,  140.0, 44.0,  -12.0, 12.0, 6.5, 22.0, 9.0 },
            new object[] { "Login.Shape.Leaf",   318.0, 118.0, 40.0,   20.0, 10.0, 7.5, 28.0, 10.0 },
            new object[] { "Login.Shape.Chili",  232.0, 98.0,  38.0,  -25.0, 9.0,  5.5, 20.0, 8.0 },
            new object[] { "Login.Shape.Lemon",  326.0, 262.0, 46.0,    0.0, 11.0, 8.0, 35.0, 12.0 },
            new object[] { "Login.Shape.Leaf",   112.0, 222.0, 32.0,  -30.0, 8.0,  6.0, 25.0, 9.5 },
            new object[] { "Login.Shape.Tomato", 238.0, 306.0, 34.0,   15.0, 10.0, 7.0, 24.0, 10.5 },
            new object[] { "Login.Shape.Chili",  54.0,  318.0, 40.0,   35.0, 9.0,  6.8, 18.0, 8.5 },
            new object[] { "Login.Shape.Orange", 190.0, 240.0, 36.0,    0.0, 12.0, 8.5, 30.0, 11.0 },
            new object[] { "Login.Shape.Lemon",  352.0, 40.0,  32.0,   10.0, 8.0,  5.8, 26.0, 9.0 },
            new object[] { "Login.Shape.Leaf",   268.0, 190.0, 28.0,   40.0, 9.0,  7.2, 22.0, 10.0 }
        };

        private void BuildFoodShapes()
        {
            for (var i = 0; i < FoodShapes.Length; i++)
            {
                var spec = FoodShapes[i];
                var shape = (Canvas)FindResource((string)spec[0]);
                var size = (double)spec[3];
                var angle = (double)spec[4];
                var floatAmplitude = (double)spec[5];
                var floatSeconds = (double)spec[6];
                var rotateRange = (double)spec[7];
                var rotateSeconds = (double)spec[8];

                shape.Opacity = 0;
                shape.RenderTransformOrigin = new Point(0.5, 0.5);
                shape.RenderTransform = new TransformGroup
                {
                    Children =
                    {
                        new ScaleTransform(size / 40.0, size / 40.0),   // [0]
                        new RotateTransform(angle),                      // [1]
                        new TranslateTransform()                         // [2]
                    }
                };
                Canvas.SetLeft(shape, (double)spec[1]);
                Canvas.SetTop(shape, (double)spec[2]);
                FoodLayer.Children.Add(shape);

                var appear = new DoubleAnimation(0, 0.95, TimeSpan.FromMilliseconds(700))
                {
                    BeginTime = TimeSpan.FromMilliseconds(400 + i * 120),
                    FillBehavior = FillBehavior.HoldEnd
                };
                Storyboard.SetTarget(appear, shape);
                Storyboard.SetTargetProperty(appear, new PropertyPath(OpacityProperty));

                var bob = new DoubleAnimation(-floatAmplitude, floatAmplitude, TimeSpan.FromSeconds(floatSeconds))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    BeginTime = TimeSpan.FromMilliseconds(i * 350),
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                Storyboard.SetTarget(bob, shape);
                Storyboard.SetTargetProperty(bob, new PropertyPath("(UIElement.RenderTransform).(TransformGroup.Children)[2].(TranslateTransform.Y)"));

                var spin = new DoubleAnimation(angle - rotateRange, angle + rotateRange, TimeSpan.FromSeconds(rotateSeconds))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                Storyboard.SetTarget(spin, shape);
                Storyboard.SetTargetProperty(spin, new PropertyPath("(UIElement.RenderTransform).(TransformGroup.Children)[1].(RotateTransform.Angle)"));

                var storyboard = new Storyboard();
                Timeline.SetDesiredFrameRate(storyboard, 30); // slow drift: 30 fps is plenty and halves the cost
                storyboard.Children.Add(appear);
                storyboard.Children.Add(bob);
                storyboard.Children.Add(spin);
                storyboard.Begin(this, true);
                _runningStoryboards.Add(storyboard);
            }
        }

        #endregion

        #region Greeting / hero photo

        private static string BuildGreeting(DateTime now)
        {
            if (now.Hour < 12) return "Good morning";
            if (now.Hour < 17) return "Good afternoon";
            return "Good evening";
        }

        // Still image shown under / instead of the video: <app folder>\Assets\login-hero.jpg (or add it to the project as a
        // Resource at Assets/login-hero.jpg). When neither exists the warm gradient is used.
        private void LoadHeroPhoto()
        {
            var image = TryLoadImage(new Uri(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "login-hero.jpg"), UriKind.Absolute), checkFile: true)
                        ?? TryLoadImage(new Uri("pack://application:,,,/Assets/login-hero.jpg", UriKind.Absolute), checkFile: false);
            if (image == null) return;

            HeroPhoto.Background = new ImageBrush(image)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center
            };
            HeroPhoto.Visibility = Visibility.Visible;
        }

        private static BitmapImage TryLoadImage(Uri uri, bool checkFile)
        {
            try
            {
                if (checkFile && !File.Exists(uri.LocalPath)) return null;

                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 1000;
                bitmap.UriSource = uri;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch
            {
                return null; // missing / unreadable -> gradient fallback
            }
        }

        #endregion

        #region Window chrome

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            // Bubbling event: an open ComboBox drop-down handles Esc itself first.
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                Close();
            }
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;

            // Don't start a drag from interactive controls.
            for (var node = e.OriginalSource as DependencyObject; node != null && !ReferenceEquals(node, sender); node = ParentOf(node))
            {
                if (node is ButtonBase || node is TextBoxBase || node is PasswordBox ||
                    node is ComboBox || node is ScrollBar || node is Popup)
                    return;
            }

            try { DragMove(); }
            catch (InvalidOperationException) { /* button released before the drag began */ }
        }

        private static DependencyObject ParentOf(DependencyObject node)
        {
            if (node is Visual || node is System.Windows.Media.Media3D.Visual3D)
                return VisualTreeHelper.GetParent(node);

            var content = node as ContentElement;
            return (content != null ? ContentOperations.GetParent(content) : null) ?? LogicalTreeHelper.GetParent(node);
        }

        #endregion

        #region Password box / reveal toggle

        private void PasswordBox_Changed(object sender, RoutedEventArgs e)
        {
            var box = (PasswordBox)sender;

            if (DataContext is LoginViewModel vm)
                vm.Password = box.Password;

            PasswordPlaceholder.Visibility = string.IsNullOrEmpty(box.Password) ? Visibility.Visible : Visibility.Collapsed;

            if (!_syncingPassword)
            {
                _syncingPassword = true;
                PasswordRevealBox.Text = box.Password;
                _syncingPassword = false;
            }
        }

        private void PasswordRevealBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingPassword) return;

            _syncingPassword = true;
            PasswordBox.Password = PasswordRevealBox.Text; // raises PasswordChanged -> pushes into the ViewModel
            _syncingPassword = false;
        }

        private void RevealToggle_Changed(object sender, RoutedEventArgs e)
        {
            var reveal = RevealToggle.IsChecked == true;

            // Make sure both inputs hold the same value before swapping.
            _syncingPassword = true;
            if (reveal) PasswordRevealBox.Text = PasswordBox.Password;
            else PasswordBox.Password = PasswordRevealBox.Text;
            _syncingPassword = false;

            PasswordBox.Visibility = reveal ? Visibility.Collapsed : Visibility.Visible;
            PasswordRevealBox.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
            RevealToggle.ToolTip = reveal ? "Hide password" : "Show password";
            AutomationPropertiesName(RevealToggle, reveal ? "Hide password" : "Show password");

            if (reveal)
            {
                PasswordRevealBox.Focus();
                PasswordRevealBox.CaretIndex = PasswordRevealBox.Text.Length;
            }
            else
            {
                PasswordBox.Focus();
                MovePasswordCaretToEnd();
            }
        }

        private static void AutomationPropertiesName(DependencyObject element, string name)
        {
            System.Windows.Automation.AutomationProperties.SetName(element, name);
        }

        private void MovePasswordCaretToEnd()
        {
            try
            {
                // PasswordBox.Select is internal; this is the usual way to put the caret at the end.
                typeof(PasswordBox)
                    .GetMethod("Select", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(PasswordBox, new object[] { PasswordBox.Password.Length, 0 });
            }
            catch
            {
                // cosmetic only
            }
        }

        // Enter on the password field signs in (the old behaviour only moved focus to the button).
        private void Password_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;

            e.Handled = true;
            if (DataContext is LoginViewModel vm && vm.LoginCommand.CanExecute(null))
                vm.LoginCommand.Execute(null);
        }

        #endregion

        #region Caps Lock

        private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
        {
            UpdateCapsLockWarning(Keyboard.FocusedElement);
        }

        private void Window_KeyboardFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
        {
            UpdateCapsLockWarning(e.NewFocus);
        }

        private void Window_Activated(object sender, EventArgs e)
        {
            UpdateCapsLockWarning(Keyboard.FocusedElement);
        }

        private void UpdateCapsLockWarning(IInputElement focused)
        {
            var onPassword = ReferenceEquals(focused, PasswordBox) || ReferenceEquals(focused, PasswordRevealBox);
            CapsLockWarning.Visibility = onPassword && Keyboard.IsKeyToggled(Key.CapsLock)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        #endregion

        #region Failed-login shake

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is INotifyPropertyChanged oldVm)
                oldVm.PropertyChanged -= ViewModel_PropertyChanged;
            if (e.NewValue is INotifyPropertyChanged newVm)
                newVm.PropertyChanged += ViewModel_PropertyChanged;
        }

        private void ViewModel_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LoginViewModel.HasError) && sender is LoginViewModel vm && vm.HasError)
                Dispatcher.BeginInvoke(new Action(Shake));
        }

        private void Shake()
        {
            var animation = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
            double[] offsets = { 0, -10, 9, -7, 5, -3, 0 };
            for (var i = 0; i < offsets.Length; i++)
            {
                animation.KeyFrames.Add(new LinearDoubleKeyFrame(
                    offsets[i],
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 70))));
            }

            ShakeTransform.BeginAnimation(TranslateTransform.XProperty, animation);
        }

        #endregion

        #region Existing handlers (unchanged behaviour)

        private void MoveFocusOnEnter(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                if (sender is FrameworkElement element)
                {
                    // Push latest value into ViewModel → triggers validation
                    var binding = element.GetBindingExpression(TextBox.TextProperty);
                    binding?.UpdateSource();

                    // Check if this control has any validation errors
                    if (Validation.GetHasError(element))
                    {
                        e.Handled = true; // stay here, don't move
                        return;
                    }

                    // No errors → move focus to next control
                    e.Handled = true;
                    var request = new TraversalRequest(FocusNavigationDirection.Next);
                    element.MoveFocus(request);
                }
            }
        }

        private void SubmitOnEnter(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                var button = sender as Button;
                button?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        }

        #endregion
    }

    /// <summary>Visible when the bound text is null/empty - used for input placeholders.</summary>
    public class EmptyToVisibleConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
