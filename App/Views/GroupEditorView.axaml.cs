namespace Assistant.Views;

public partial class GroupEditorView : UserControl
{
    public GroupEditorView()
    {
        InitializeComponent();
        Loaded += (_, _) => GroupName.Focus();
    }
}
