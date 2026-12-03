namespace Oshpazim.Api.Telegram;

/// <summary>
/// In-memory effects that must wait until the scope's transaction has committed: waking a worker (it would find
/// nothing before the commit), dropping a cached bot client (another call could cache the old token again).
/// </summary>
public sealed class AfterCommit
{
    private readonly List<Action> _actions = [];

    public void Add(Action action) => _actions.Add(action);

    public void Run()
    {
        foreach (var action in _actions)
        {
            action();
        }

        _actions.Clear();
    }
}
