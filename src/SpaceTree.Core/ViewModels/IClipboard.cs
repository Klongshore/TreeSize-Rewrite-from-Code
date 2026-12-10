namespace SpaceTree.Core.ViewModels;

/// <summary>The system clipboard; the App implements it with <c>System.Windows.Clipboard.SetText</c>.</summary>
public interface IClipboard
{
    void SetText(string text);
}
