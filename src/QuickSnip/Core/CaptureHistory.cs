namespace QuickSnip.Core;

/// <summary>In-memory list of the most recent capture file paths, newest first.</summary>
public class CaptureHistory
{
    public const int Capacity = 5;
    private readonly List<string> _paths = new();

    public event Action? Changed;

    public IReadOnlyList<string> Paths => _paths;

    public void Add(string path)
    {
        _paths.Remove(path);
        _paths.Insert(0, path);
        if (_paths.Count > Capacity)
            _paths.RemoveRange(Capacity, _paths.Count - Capacity);
        Changed?.Invoke();
    }
}
