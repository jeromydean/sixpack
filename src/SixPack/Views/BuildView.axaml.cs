using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SixPack.ViewModels;

namespace SixPack.Views;

public static class BuildLogConverters
{
  public static readonly IValueConverter Wrap =
    new FuncValueConverter<bool, TextWrapping>(wrap => wrap ? TextWrapping.Wrap : TextWrapping.NoWrap);
}

public partial class BuildView : UserControl
{
  private BuildViewModel? _model;
  private ScrollViewer? _scroll;
  private bool _adjusting;
  private bool _pauseAtBottom;
  private bool _scrollQueued;
  private bool _userMoved;
  private bool _draggingBar;

  public BuildView()
  {
    InitializeComponent();
    DataContextChanged += OnDataContextChanged;
    LogList.TemplateApplied += (_, _) => AttachScroll();
    Loaded += (_, _) => AttachScroll();
    FilterBox.KeyDown += OnFilterKeyDown;
    LogList.AddHandler(InputElement.KeyDownEvent, OnLogKeyTunnel, RoutingStrategies.Tunnel);
  }

  protected override void OnKeyDown(KeyEventArgs e)
  {
    if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
    {
      FilterBox.Focus();
      FilterBox.SelectAll();
      e.Handled = true;
      return;
    }

    base.OnKeyDown(e);
  }

  private void OnDataContextChanged(object? sender, EventArgs e)
  {
    if (_model is not null)
    {
      _model.Log.CollectionChanged -= OnLogChanged;
      _model.TailRequested -= OnTailRequested;
    }

    _model = DataContext as BuildViewModel;
    if (_model is null)
    {
      return;
    }

    _model.Log.CollectionChanged += OnLogChanged;
    _model.TailRequested += OnTailRequested;
  }

  private void AttachScroll()
  {
    ScrollViewer? scroll = LogList.FindDescendantOfType<ScrollViewer>();
    if (scroll is null || scroll == _scroll)
    {
      return;
    }

    if (_scroll is not null)
    {
      _scroll.ScrollChanged -= OnScrollChanged;
      _scroll.RemoveHandler(InputElement.PointerWheelChangedEvent, OnUserWheel);
      _scroll.PointerPressed -= OnScrollPointerPressed;
      _scroll.PointerReleased -= OnScrollPointerReleased;
      _scroll.PointerMoved -= OnScrollPointerMoved;
    }

    _scroll = scroll;
    _scroll.ScrollChanged += OnScrollChanged;
    _scroll.AddHandler(InputElement.PointerWheelChangedEvent, OnUserWheel, RoutingStrategies.Tunnel);
    _scroll.PointerPressed += OnScrollPointerPressed;
    _scroll.PointerReleased += OnScrollPointerReleased;
    _scroll.PointerMoved += OnScrollPointerMoved;
  }

  private void OnLogChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
  {
    if (_model?.IsFollowing == true)
    {
      QueueScroll();
    }
  }

  private void OnTailRequested(object? sender, EventArgs e)
  {
    _pauseAtBottom = false;
    QueueScroll();
  }

  private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
  {
    if (_adjusting || _model is null || !_userMoved)
    {
      return;
    }

    if (!_draggingBar)
    {
      _userMoved = false;
    }

    if (e.OffsetDelta.Y == 0)
    {
      return;
    }

    if (IsAtBottom())
    {
      if (_pauseAtBottom)
      {
        return;
      }

      _model.IsFollowing = true;
      _model.Unread = 0;
      return;
    }

    _pauseAtBottom = false;
    _model.IsFollowing = false;
  }

  private void OnFollowClick(object? sender, RoutedEventArgs e)
  {
    if (_model is null)
    {
      return;
    }

    if (_model.IsFollowing)
    {
      _model.IsFollowing = false;
      _pauseAtBottom = true;
      return;
    }

    JumpToLatest();
  }

  private void OnJumpToLatestClick(object? sender, RoutedEventArgs e)
  {
    JumpToLatest();
  }

  private void JumpToLatest()
  {
    if (_model is null)
    {
      return;
    }

    _pauseAtBottom = false;
    _model.IsFollowing = true;
    _model.Unread = 0;
    QueueScroll();
  }

  private void QueueScroll()
  {
    if (_scrollQueued)
    {
      return;
    }

    _scrollQueued = true;
    Dispatcher.UIThread.Post(() =>
    {
      _scrollQueued = false;
      if (_model is null || !_model.IsFollowing || _model.Log.Count == 0)
      {
        return;
      }

      _adjusting = true;
      LogList.ScrollIntoView(_model.Log[^1]);
      Dispatcher.UIThread.Post(() => _adjusting = false, DispatcherPriority.Loaded);
    }, DispatcherPriority.Background);
  }

  private bool IsAtBottom()
  {
    if (_scroll is null)
    {
      return true;
    }

    double distance = _scroll.Extent.Height - _scroll.Viewport.Height - _scroll.Offset.Y;
    return distance <= 24;
  }

  private async void OnCopyClick(object? sender, RoutedEventArgs e)
  {
    await CopyAsync(selectedOnly: true);
  }

  private async void OnCopyAllClick(object? sender, RoutedEventArgs e)
  {
    await CopyAsync(selectedOnly: false);
  }

  private void OnSelectAllClick(object? sender, RoutedEventArgs e)
  {
    LogList.SelectAll();
  }

  private void OnFilterKeyDown(object? sender, KeyEventArgs e)
  {
    if (e.Key == Key.Escape && _model is not null)
    {
      _model.Filter = "";
      e.Handled = true;
    }
  }

  private void OnClearClick(object? sender, RoutedEventArgs e)
  {
    _model?.ClearLogCommand.Execute(null);
  }

  private void OnUserWheel(object? sender, PointerWheelEventArgs e)
  {
    MarkUserScroll();
  }

  private void OnLogKeyTunnel(object? sender, KeyEventArgs e)
  {
    if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
    {
      MarkUserScroll();
    }
  }

  private void OnScrollPointerPressed(object? sender, PointerPressedEventArgs e)
  {
    if (IsScrollBar(e.Source))
    {
      _draggingBar = true;
      _userMoved = true;
    }
  }

  private void OnScrollPointerMoved(object? sender, PointerEventArgs e)
  {
    if (_draggingBar)
    {
      _userMoved = true;
    }
  }

  private void OnScrollPointerReleased(object? sender, PointerReleasedEventArgs e)
  {
    _draggingBar = false;
    Dispatcher.UIThread.Post(() =>
    {
      if (!_draggingBar)
      {
        _userMoved = false;
      }
    }, DispatcherPriority.SystemIdle);
  }

  private static bool IsScrollBar(object? source)
  {
    return source is Visual visual && (visual is ScrollBar || visual.FindAncestorOfType<ScrollBar>() is not null);
  }

  private void MarkUserScroll()
  {
    _userMoved = true;
    Dispatcher.UIThread.Post(() =>
    {
      if (!_draggingBar)
      {
        _userMoved = false;
      }
    }, DispatcherPriority.SystemIdle);
  }

  private void OnLogKeyDown(object? sender, KeyEventArgs e)
  {
    if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
    {
      return;
    }

    if (e.Key == Key.C)
    {
      _ = CopyAsync(selectedOnly: !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
      e.Handled = true;
    }
    else if (e.Key == Key.A)
    {
      LogList.SelectAll();
      e.Handled = true;
    }
  }

  private async Task CopyAsync(bool selectedOnly)
  {
    BuildViewModel? model = _model;
    if (model is null)
    {
      return;
    }

    List<BuildLogLine> selected = [];
    System.Collections.IList? picked = LogList.SelectedItems;
    if (selectedOnly && picked is not null)
    {
      foreach (object? item in picked)
      {
        if (item is BuildLogLine line)
        {
          selected.Add(line);
        }
      }

      selected.Sort((left, right) => model.Log.IndexOf(left).CompareTo(model.Log.IndexOf(right)));
    }

    string text = model.Export(selected);
    if (text.Length == 0)
    {
      return;
    }

    IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
    if (clipboard is not null)
    {
      await clipboard.SetTextAsync(text);
    }
  }
}
