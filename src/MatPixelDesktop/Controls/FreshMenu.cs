using Avalonia.Controls;

namespace MatPixelDesktop.Controls;

/// <summary>A menu whose entries are made each time it opens. (Entries put into the list of a <see cref="MenuFlyout"/> while it opens do not show.)</summary>
internal sealed class FreshMenu(Func<IEnumerable<Control>> make) : MenuFlyout
{
    private MenuFlyoutPresenter? _presenter;

    protected override Control CreatePresenter() => _presenter = new MenuFlyoutPresenter();

    protected override void OnOpening(System.ComponentModel.CancelEventArgs args)
    {
        _presenter!.ItemsSource = make().ToList();
        base.OnOpening(args);
    }
}
