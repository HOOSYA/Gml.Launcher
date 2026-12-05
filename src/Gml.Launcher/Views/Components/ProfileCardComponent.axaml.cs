using System.Windows.Input;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;

namespace Gml.Launcher.Views.Components;

public class ProfileCardComponent : TemplatedControl
{
    public static readonly StyledProperty<string?> UserNameProperty =
        AvaloniaProperty.Register<ProfileCardComponent, string?>(nameof(UserName));

    public static readonly StyledProperty<string?> BalanceProperty =
        AvaloniaProperty.Register<ProfileCardComponent, string?>(nameof(Balance));

    public static readonly StyledProperty<Bitmap?> AvatarProperty =
        AvaloniaProperty.Register<ProfileCardComponent, Bitmap?>(nameof(Avatar));

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<ProfileCardComponent, ICommand?>(nameof(Command));

    public string? UserName
    {
        get => GetValue(UserNameProperty);
        set => SetValue(UserNameProperty, value);
    }

    public string? Balance
    {
        get => GetValue(BalanceProperty);
        set => SetValue(BalanceProperty, value);
    }

    public Bitmap? Avatar
    {
        get => GetValue(AvatarProperty);
        set => SetValue(AvatarProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }
}
