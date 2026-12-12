using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Rise.App.Player;

/// <summary>
/// Exposes <see cref="ContentUnavailableView"/> types to Microsoft UI Automation.
/// </summary>
public sealed partial class ContentUnavailableViewAutomationPeer : FrameworkElementAutomationPeer
{
    public ContentUnavailableViewAutomationPeer(FrameworkElement owner) : base(owner)
    {
    }

    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        return AutomationControlType.StatusBar;
    }

    protected override string GetClassNameCore()
    {
        return nameof(ContentUnavailableView);
    }

    internal void RaiseIsOpen(string displayString)
    {
        RaiseNotificationEvent(
            AutomationNotificationKind.Other,
            AutomationNotificationProcessing.CurrentThenMostRecent,
            displayString,
            "ContentUnavailableViewIsOpenActivityId");
    }
}
