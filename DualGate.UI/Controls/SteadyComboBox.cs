using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace DualGate.Controls;

/// <summary>Закрытый список не меняет выбор колесом мыши: колесо прокручивает страницу.</summary>
public sealed partial class SteadyComboBox : ComboBox
{
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        if (IsDropDownOpen) base.OnPointerWheelChanged(e);
    }
}
