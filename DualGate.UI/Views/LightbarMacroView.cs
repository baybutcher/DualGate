using DualGate.Controls;
using DualGate.Services;
using DS4WinWPF.DS4Forms.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace DualGate.Views;

/// <summary>Последовательность цветов подсветки, которая запускается кнопкой. Результат — в <see cref="Result"/>.</summary>
public sealed partial class LightbarMacroView : EditorView
{
    private readonly List<LightbarMacroElement> steps;
    private readonly ListView list = new();
    private readonly Button delete, clear;
    private readonly TextBlock empty = new() { Text = Loc.Get("Ui.MacroEmpty"), Margin = new Thickness(12) };

    public LightbarMacro Result { get; }

    // Поля новой строки, их меняет форма.
    public Color StepColor { get; set; } = Color.FromArgb(255, 255, 255, 255);
    public int StepLength { get; set; } = 100;

    public LightbarMacroView(LightbarMacro source, int device)
    {
        Result = new LightbarMacro(source.Active, [.. source.Macro], source.Trigger, source.CancelCurrent);
        steps = [.. Result.Macro];

        // Палитра — отдельной карточкой, как в особых действиях. Поля ниже одной ширины.
        var color = new Form(this) { Cards = true, EqualFields = true };
        color.Icon("\uE790").Color("Ui.LightbarColor", () => StepColor, picked =>
        {
            StepColor = picked;
            Lightbar.Preview(device, picked);
        }, opened: () => Lightbar.Preview(device, StepColor), closed: () => Lightbar.EndPreview(device));

        var step = new Form(this) { EqualFields = true };
        step.Group();
        step.Number("Ui.LengthMs", nameof(StepLength), 1, 60000, 10);
        var add = step.Button("Ui.AddColor", () =>
        {
            int index = list.SelectedIndex >= 0 ? list.SelectedIndex + 1 : steps.Count;
            steps.Insert(index, new LightbarMacroElement(StepColor.ToDs4(), (uint)StepLength));
            Rebuild(index); // следующий цвет встанет за этим
        });
        add.HorizontalAlignment = HorizontalAlignment.Stretch;

        delete = Button("Delete", () =>
        {
            int index = list.SelectedIndex;
            if (index < 0) return;
            steps.RemoveAt(index);
            Rebuild(Math.Min(index, steps.Count - 1));
        });
        clear = Button("Clear", () =>
        {
            steps.Clear();
            Rebuild();
        });
        delete.HorizontalAlignment = clear.HorizontalAlignment = HorizontalAlignment.Stretch;
        var buttons = new Grid { ColumnSpacing = 8, Children = { delete, clear } };
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        buttons.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(clear, 1);

        var options = new Form(Result) { EqualFields = true };
        options.Group();
        options.Choice("Trigger", nameof(Result.Trigger),
        [
            (Loc.Get("Ui.TriggerPress"), LightbarMacroTrigger.Press),
            (Loc.Get("Ui.TriggerRelease"), LightbarMacroTrigger.Release),
        ]);
        options.Note(Loc.Get("CancelCurrentMacroTooltip")).Toggle("CancelCurrentMacro", nameof(Result.CancelCurrent));

        // Слева только список, справа всё остальное — как в окне обычного макроса.
        var side = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, // полоса есть, только когда настройки не помещаются
            Margin = new Thickness(0, 0, -16, 0), // и стоит рядом с карточками, а не поверх них
            Content = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 16, 0), Children = { color.Root, step.Root, buttons, options.Root } },
        };
        Grid.SetColumn(side, 1);
        var body = new Grid
        {
            Padding = new Thickness(20, 0, 20, 20),
            ColumnSpacing = 20,
            Children =
            {
                new Border { Style = (Style)Application.Current.Resources["CardStyle"], Padding = new Thickness(4), Child = new Grid { Children = { empty, list } } },
                side,
            },
        };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SideWidth) });

        list.SelectionChanged += (_, _) => UpdateButtons();
        Rebuild();
        Content = Narrow(Layout(Header(Title(Loc.Get("Ui.ExtraColors")), CancelButton(), SaveButton()), body));
    }

    private void UpdateButtons()
    {
        delete.IsEnabled = list.SelectedIndex >= 0;
        clear.IsEnabled = steps.Count > 0;
    }

    private void Rebuild(int select = -1)
    {
        list.Items.Clear();
        foreach (var step in steps)
        {
            list.Items.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
                Children =
                {
                    new Border { Width = 36, Height = 18, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(step.Color.ToUi()) },
                    new TextBlock { Text = Loc.Format("Ui.WaitStep", step.Length) },
                },
            });
        }
        list.SelectedIndex = select;
        if (select >= 0) list.ScrollIntoView(list.SelectedItem);
        UpdateButtons();
        empty.Visibility = steps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnClosing(bool save)
    {
        if (save) Result.Macro = [.. steps];
    }
}
