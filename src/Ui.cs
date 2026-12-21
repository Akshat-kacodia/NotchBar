using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NotchBar
{
    // Small building blocks shared by every panel.
    static class Ui
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Glyphs = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly Brush Panel = B("#0A0A0C"), Card = B("#14FFFFFF"), CardHi = B("#26FFFFFF"), Solid = B("#2C2E35"), Line = B("#26282E"),
            White = B("#F5F5F7"), Dim = B("#BCBFC7"), Amber = B("#F7B940"), Green = B("#4CD07D"), Red = B("#FF6B62"), RecordRed = B("#D93A32"), Clear = Brushes.Transparent;

        public const string Home = "\uE80F", Calendar = "\uE787", Folder = "\uE8B7", Paste = "\uE77F", Sliders = "\uE9E9", Apps = "\uE71D",
            Search = "\uE721", Pin = "\uE718", Unpin = "\uE77A", Gear = "\uE713", Play = "\uF5B0", Pause = "\uE769", Prev = "\uE892", Next = "\uE893",
            Timer = "\uE916", Reset = "\uE72C", Sun = "\uE706", Moon = "\uE708", Cloud = "\uE753", Drop = "\uEB42", Bolt = "\uE945", Note = "\uE70B",
            Upload = "\uE898", Close = "\uE711", Trash = "\uE74D", Vol = "\uE767", Mute = "\uE74F", Wifi = "\uE701", Bluetooth = "\uE702",
            Camera = "\uE722", Lock = "\uE72E", Coffee = "\uEC32", Desktop = "\uE7F4", Left = "\uE76B", Right = "\uE76C", Music = "\uE8D6", Power = "\uE7E8", CopyGlyph = "\uE8C8", Record = "\uE7C8", Film = "\uE714", Letters = "\uE8C1", Shuffle = "\uE8B1", RepeatAll = "\uE8EE", RepeatOne = "\uE8ED", Download = "\uE896", Phone = "\uE8EA", Headphones = "\uE7F6", BatteryGlyph = "\uE83F";

        static Brush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Btn' TargetType='Button'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='#F5F5F7'/>
    <Setter Property='Focusable' Value='False'/><Setter Property='Cursor' Value='Hand'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='bd' CornerRadius='{Binding Tag, RelativeSource={RelativeSource TemplatedParent}, FallbackValue=10, TargetNullValue=10}' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
        <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
      </Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.82'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='bd' Property='Opacity' Value='0.6'/></Trigger>
      </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Thumb' TargetType='Thumb'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'>
      <Grid Background='Transparent' Width='14' Height='18'><Ellipse Width='12' Height='12' Fill='White'/></Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Fill' TargetType='RepeatButton'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'>
      <Grid Background='Transparent'><Border Height='4' CornerRadius='2' Background='{TemplateBinding Background}'/></Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='Slider'>
    <Setter Property='Focusable' Value='False'/><Setter Property='IsMoveToPointEnabled' Value='True'/><Setter Property='Height' Value='18'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
      <Track x:Name='PART_Track'>
        <Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource Fill}' Background='#F5F5F7' Command='Slider.DecreaseLarge'/></Track.DecreaseRepeatButton>
        <Track.Thumb><Thumb Style='{StaticResource Thumb}'/></Track.Thumb>
        <Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource Fill}' Background='#38FFFFFF' Command='Slider.IncreaseLarge'/></Track.IncreaseRepeatButton>
      </Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='BarThumb' TargetType='Thumb'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'><Border CornerRadius='2' Background='#50FFFFFF'/></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='4'/><Setter Property='MinWidth' Value='4'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True'><Track.Thumb><Thumb Style='{StaticResource BarThumb}'/></Track.Thumb></Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='#F5F5F7'/><Setter Property='CaretBrush' Value='#F5F5F7'/>
    <Setter Property='SelectionBrush' Value='#F7B940'/><Setter Property='BorderThickness' Value='0'/><Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Grid Background='Transparent'>
        <TextBlock x:Name='hint' Text='{TemplateBinding Tag}' Foreground='#BCBFC7' Margin='2,0,0,0' TextWrapping='Wrap' Visibility='Collapsed' IsHitTestVisible='False'/>
        <ScrollViewer x:Name='PART_ContentHost'/>
      </Grid>
      <ControlTemplate.Triggers><Trigger Property='Text' Value=''><Setter TargetName='hint' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ToolTip'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
      <Border Background='#2C2E35' CornerRadius='6' Padding='8,4'><ContentPresenter TextElement.Foreground='#F5F5F7' TextElement.FontSize='12'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";

        public static readonly ResourceDictionary Res = (ResourceDictionary)XamlReader.Parse(Styles);

        public static TextBlock Text(string s, double size, Brush color, bool bold)
        {
            var t = new TextBlock();
            t.Text = s; t.FontSize = size; t.Foreground = color;
            t.FontFamily = size >= 20 ? Display : Font;
            t.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        public static TextBlock Icon(string glyph, double size, Brush color)
        {
            var t = Text(glyph, size, color, false);
            t.FontFamily = Glyphs;
            t.TextTrimming = TextTrimming.None;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            return t;
        }

        public static Button Button(object content, double radius, Brush bg, string tip, Action click)
        {
            var b = new Button();
            b.Style = (Style)Res["Btn"];
            b.Content = content; b.Background = bg;
            b.Tag = new CornerRadius(radius);
            if (tip != null) { b.ToolTip = tip; System.Windows.Automation.AutomationProperties.SetName(b, tip); }
            b.Click += (s, e) =>
            {
                e.Handled = true;
                try { click(); } catch (Exception ex) { Log.Error("click " + tip, ex); }
            };
            return b;
        }

        public static Button IconButton(string glyph, double box, double size, Brush bg, string tip, Action click)
        {
            var b = Button(Icon(glyph, size, White), box / 2, bg, tip, click);
            b.Width = box; b.Height = box;
            return b;
        }

        public static Button TextButton(string s, string tip, Action click)
        {
            var b = Button(Text(s, 12, White, true), 13, CardHi, tip, click);
            b.Padding = new Thickness(12, 4, 12, 5);
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        public static Border MakeCard(UIElement child, double pad)
        {
            var c = new Border();
            c.Background = Card; c.CornerRadius = new CornerRadius(16); c.Padding = new Thickness(pad); c.Child = child;
            return c;
        }

        public static StackPanel Row(params UIElement[] items) { return Stack(Orientation.Horizontal, items); }
        public static StackPanel Col(params UIElement[] items) { return Stack(Orientation.Vertical, items); }
        static StackPanel Stack(Orientation o, UIElement[] items)
        {
            var p = new StackPanel();
            p.Orientation = o;
            foreach (var i in items) p.Children.Add(i);
            return p;
        }

        public static Grid Columns(params string[] widths)
        {
            var g = new Grid();
            foreach (var w in widths) { var c = new ColumnDefinition(); c.Width = Len(w); g.ColumnDefinitions.Add(c); }
            return g;
        }
        public static Grid Rows(params string[] heights)
        {
            var g = new Grid();
            foreach (var h in heights) { var r = new RowDefinition(); r.Height = Len(h); g.RowDefinitions.Add(r); }
            return g;
        }
        static GridLength Len(string s) { return (GridLength)new GridLengthConverter().ConvertFromInvariantString(s); }

        public static T At<T>(this T e, int row, int col) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, col); return e; }
        public static T M<T>(this T e, double l, double t, double r, double b) where T : FrameworkElement { e.Margin = new Thickness(l, t, r, b); return e; }
        public static T Top<T>(this T e) where T : FrameworkElement { e.VerticalAlignment = VerticalAlignment.Top; return e; }
        public static T Add<T>(this T p, UIElement c) where T : Panel { p.Children.Add(c); return p; }

        public static ScrollViewer Scroll(UIElement c, bool horizontal)
        {
            var s = new ScrollViewer();
            s.Content = c; s.Focusable = false;
            s.VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            s.HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
            if (horizontal) s.PreviewMouseWheel += (o, e) => { s.ScrollToHorizontalOffset(s.HorizontalOffset - e.Delta); e.Handled = true; };
            return s;
        }

        // Slight overshoot, for the pill growing and shrinking. Never use it to reach zero: it would dip below.
        public static void Spring(FrameworkElement e, DependencyProperty p, double to, int ms)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            var ease = new BackEase(); ease.Amplitude = 0.35; ease.EasingMode = EasingMode.EaseOut;
            a.EasingFunction = ease;
            e.BeginAnimation(p, a);
        }

        public static void Animate(FrameworkElement e, DependencyProperty p, double to, int ms, int delay)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            a.BeginTime = TimeSpan.FromMilliseconds(delay);
            var ease = new QuinticEase(); ease.EasingMode = EasingMode.EaseOut;
            a.EasingFunction = ease;
            e.BeginAnimation(p, a);
        }
    }
}
