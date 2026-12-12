using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Rise.App.Player;

/// <summary>
/// Represents a control that displays placeholder content when no data is present.
/// </summary>
/// <remarks>
/// Once the control is open, any changes made to the various properties, like updating
/// the message, will not raise an automation notification. To ensure screen reader users
/// are notified of new content, close and re-open the control.
/// </remarks>
public sealed partial class ContentUnavailableView : ContentControl
{
    private const string ContentUnavailableViewCollapsedStateName = "ContentUnavailableViewCollapsed";
    private const string ContentUnavailableViewVisibleStateName = "ContentUnavailableViewVisible";
    private const string ContentCollapsedStateName = "ContentCollapsed";
    private const string ContentVisibleStateName = "ContentVisible";
    private const string TitleTextBlockCollapsedStateName = "TitleTextBlockCollapsed";
    private const string TitleTextBlockVisibleStateName = "TitleTextBlockVisible";
    private const string MessageTextBlockCollapsedStateName = "MessageTextBlockCollapsed";
    private const string MessageTextBlockVisibleStateName = "MessageTextBlockVisible";
    private const string ActionContentCollapsedStateName = "ActionContentCollapsed";
    private const string ActionContentVisibleStateName = "ActionContentVisible";

    public ContentUnavailableView()
    {
        this.DefaultStyleKey = typeof(ContentUnavailableView);
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new ContentUnavailableViewAutomationPeer(this);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        UpdateVisibility();
        UpdateContent();
        UpdateTitle();
        UpdateMessage();
        UpdateActionContent();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        UpdateContent();
    }

    protected override void OnContentTemplateChanged(DataTemplate oldContentTemplate, DataTemplate newContentTemplate)
    {
        base.OnContentTemplateChanged(oldContentTemplate, newContentTemplate);
        UpdateContent();
    }

    private void OnPropertyChanged(DependencyPropertyChangedEventArgs args)
    {
        var property = args.Property;

        if (property == IsOpenProperty)
        {
            UpdateVisibility();
        }
        else if (property == ContentProperty || property == ContentTemplateProperty)
        {
            UpdateContent();
        }
        else if (property == TitleProperty)
        {
            UpdateTitle();
        }
        else if (property == MessageProperty)
        {
            UpdateMessage();
        }
        else if (property == ActionContentProperty)
        {
            UpdateActionContent();
        }
    }

    private void UpdateVisibility()
    {
        if (IsOpen)
        {
            if (FrameworkElementAutomationPeer.FromElement(this) is ContentUnavailableViewAutomationPeer peer)
            {
                peer.RaiseIsOpen(GetNotificationString());
            }

            VisualStateManager.GoToState(this, ContentUnavailableViewVisibleStateName, false);
            AutomationProperties.SetAccessibilityView(this, AccessibilityView.Control);
        }
        else
        {
            VisualStateManager.GoToState(this, ContentUnavailableViewCollapsedStateName, false);
            AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        }
    }

    private void UpdateContent()
    {
        string stateName = Content is not null
            ? ContentVisibleStateName
            : ContentCollapsedStateName;

        VisualStateManager.GoToState(this, stateName, true);
    }

    private void UpdateTitle()
    {
        string stateName = string.IsNullOrEmpty(Title)
            ? TitleTextBlockCollapsedStateName
            : TitleTextBlockVisibleStateName;

        VisualStateManager.GoToState(this, stateName, true);
    }

    private void UpdateMessage()
    {
        string stateName = string.IsNullOrEmpty(Message)
            ? MessageTextBlockCollapsedStateName
            : MessageTextBlockVisibleStateName;

        VisualStateManager.GoToState(this, stateName, true);
    }

    private void UpdateActionContent()
    {
        string stateName = ActionContent is not null
            ? ActionContentVisibleStateName
            : ActionContentCollapsedStateName;

        VisualStateManager.GoToState(this, stateName, true);
    }

    private string GetNotificationString()
    {
        if (!string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(Message))
        {
            return $"{Title}; {Message}";
        }
        else if (!string.IsNullOrWhiteSpace(Title))
        {
            return Title!;
        }
        else
        {
            return Message ?? string.Empty;
        }
    }
}
