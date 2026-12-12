namespace VoidGuitar.Audio.Abstractions;

public readonly ref struct AudioStatusScope
{
    private readonly Lock.Scope _scope;
    private readonly IAudioInputService _source;
    private readonly AudioInputStatus _before;
    private readonly Action<AudioInputStatus>? _notify;

    public AudioStatusScope(Lock sync, IAudioInputService source, Action<AudioInputStatus>? notify)
    {
        _scope = sync.EnterScope();
        _source = source;
        _before = source.Status;
        _notify = notify;
    }

    public void Dispose()
    {
        AudioInputStatus after = _source.Status;
        _scope.Dispose();
        if (after != _before)
        {
            _notify?.Invoke(after);
        }
    }
}
