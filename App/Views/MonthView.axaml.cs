namespace Assistant.Views;

public partial class MonthView : UserControl
{
    public MonthView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MonthModel vm) return;
            Month.ColumnDefinitions = new(vm.Compact ? "*" : "*,285");
            Month.RowDefinitions = new(vm.Compact ? "1.2*,*" : "*");
        };
    }
}
