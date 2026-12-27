using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DualGate.Models;

public abstract partial class ObservableModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected void Raise([CallerMemberName] string name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Пустое имя — «изменилось всё»: привязки перечитают каждое свойство.</summary>
    protected void RaiseAll() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
}
