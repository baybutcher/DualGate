using DualGate.Controls;
using DualGate.Services;

namespace DualGate.Views;

/// <summary>Связка двух столбцов таблицы: правка одного повторяется в другом.</summary>
public sealed partial class ProfileEditor
{
    /// <summary>Свойства с одинаковым смыслом у двух частей: сами части и приставки имён, если обе лежат в одной модели.</summary>
    private sealed record Pair(Func<object> Left, Func<object> Right, string LeftPrefix, string RightPrefix, string[] Names)
    {
        public bool Equal => Names.All(name => Same(Read(Left(), LeftPrefix + name), Read(Right(), RightPrefix + name)));

        public void Copy(bool toRight)
        {
            object source = toRight ? Left() : Right(), target = toRight ? Right() : Left();
            var (from, to) = toRight ? (LeftPrefix, RightPrefix) : (RightPrefix, LeftPrefix);
            foreach (string name in Names)
            {
                object value = Read(source, from + name);
                if (!Same(value, Read(target, to + name))) target.GetType().GetProperty(to + name)!.SetValue(target, value);
            }
        }

        private static object Read(object model, string name) => model.GetType().GetProperty(name)!.GetValue(model);

        // Угол поворота ядро хранит в радианах, после пересчёта он сходится не до последнего знака.
        private static bool Same(object a, object b) => (a, b) switch
        {
            (double x, double y) => Math.Abs(x - y) < 1e-6,
            (byte[] x, byte[] y) => x.SequenceEqual(y),
            _ => Equals(a, b),
        };
    }

    /// <summary>Ставит в шапку «Связать». Возвращённое действие подключает к связке форму столбца.</summary>
    private Action<Form> Link(FormTable table, params Pair[] pairs)
    {
        var link = new LinkToggle(Loc.Get("Ui.Link"));
        table.PutCorner(link);
        bool Equal() => pairs.All(p => p.Equal);
        void Copy(bool toRight)
        {
            foreach (var pair in pairs) pair.Copy(toRight);
            RefreshForms();
        }
        // У профиля с разными частями связка выключена: иначе первая же правка стёрла бы разницу.
        void Show() => link.IsChecked = Equal();
        ModelRead += Show;
        Show();
        link.Click += (_, _) =>
        {
            if (link.IsChecked != true || Equal()) return;
            Copy(toRight: true);
            dirty = true;
        };
        return form => form.Changed += () =>
        {
            if (link.IsChecked == true) Copy(toRight: form.Column == 0);
        };
    }
}
