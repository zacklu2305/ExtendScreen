using System.Windows.Media;

namespace ExtendScreen;

public class WindowItem
{
    public IntPtr Handle { get; set; }
    public string Title { get; set; } = string.Empty;
    public ImageSource? Icon { get; set; }
}
