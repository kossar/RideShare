using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Repositories;

/// <summary>
/// Tracks within a request DI scope whether a primary persistence mutation has committed.
/// </summary>
public sealed class IdempotencyMutationState : IIdempotencyMutationState
{
    private bool _inTransaction;
    private bool _wroteInTransaction;

    public bool HasCommitted { get; private set; }

    public void BeginTransaction()
    {
        _inTransaction = true;
        _wroteInTransaction = false;
    }

    public void RecordWrite()
    {
        if (_inTransaction)
        {
            _wroteInTransaction = true;
            return;
        }

        HasCommitted = true;
    }

    public void CommitTransaction()
    {
        if (_wroteInTransaction)
        {
            HasCommitted = true;
        }

        _inTransaction = false;
        _wroteInTransaction = false;
    }

    public void EndTransaction()
    {
        _inTransaction = false;
        _wroteInTransaction = false;
    }
}