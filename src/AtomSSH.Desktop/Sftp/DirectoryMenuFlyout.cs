using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using MenuFlyout = AtomUI.Desktop.Controls.MenuFlyout;
using MenuFlyoutPresenter = AtomUI.Desktop.Controls.MenuFlyoutPresenter;

namespace AtomSSH.Desktop.Sftp;

internal sealed class DirectoryMenuFlyout : MenuFlyout
{
    protected override Control CreatePresenter()
    {
        var presenter = (MenuFlyoutPresenter)base.CreatePresenter();
        // A native popup sizes its painted menu to the labels unless the presenter also has a width.
        presenter[!Layoutable.WidthProperty] = Popup[!Layoutable.WidthProperty];
        presenter.Bind(MenuFlyoutPresenter.BackgroundProperty, new DynamicResourceExtension("PaneBackground"));
        return presenter;
    }
}
