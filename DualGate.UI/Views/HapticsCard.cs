using System.ComponentModel;
using DS4Windows;
using DS4Windows.InputDevices;
using DualGate.Controls;
using DualGate.Models;
using DualGate.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DualGate.Views;

/// <summary>Audio Haptics профиля прямо в карточке контроллера: правки действуют сразу и сами записываются в профиль.</summary>
public sealed partial class HapticsCard : UserControl
{
    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item), typeof(ControllerItem),
        typeof(HapticsCard), new PropertyMetadata(null, (d, _) => ((HapticsCard)d).OnItemSet()));

    public ControllerItem Item { get => (ControllerItem)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    private Form form;
    private SmoothExpander card;
    private ControllerItem watched;

    public HapticsCard()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Loaded += (_, _) => Watch(Item);
        Unloaded += (_, _) => Watch(null);
    }

    private void OnItemSet()
    {
        Build();
        if (IsLoaded) Watch(Item);
    }

    private void Build()
    {
        if (Item is null || form is not null) return;
        form = new Form(() => Global.HapticsSettings[Item.Index]) { EqualFields = true };
        form.Root.Spacing = 4;
        HapticsRows.Add(form, () => Global.HapticsSettings[Item.Index], () => Item.Device is DualSenseDevice);
        form.Changed += () => ProfileHaptics.SaveSoon(Item.Index);
        card = new SmoothExpander("\uE995", "Audio Haptics", null) { Content = form.Root, Note = Loc.Get("Ui.HxCardNote") };
        AutomationProperties.SetName(card, "Audio Haptics");
        card.RegisterPropertyChangedCallback(Expander.IsExpandedProperty, (_, _) => Refresh());
        Content = card;
    }

    private void Watch(ControllerItem item)
    {
        if (watched is not null) watched.PropertyChanged -= OnItemChanged;
        watched = item;
        if (watched is not null) watched.PropertyChanged += OnItemChanged;
        Refresh();
    }

    // Об этом свойстве контроллер сообщает и тогда, когда профиль перечитан.
    private void OnItemChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ControllerItem.OutputTip)) Refresh();
    }

    private void Refresh()
    {
        if (card?.IsExpanded == true) form.Refresh();
    }
}
