using Efeu.Integration.Entities;
using Efeu.Integration.Persistence;
using LinqToDB;
using LinqToDB.Data;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Data.SQLite;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Transactions;

namespace Efeu.Integration.Sqlite;

internal class UnitOfWork : IEfeuUnitOfWork, IDisposable
{
    private readonly Guid id;
    private readonly DataConnection connection;

    private DataConnectionTransaction? transaction;

    private HashSet<string> locks = new HashSet<string>();
    private int depth;

    private bool isDisposed;

    public UnitOfWork(DataConnection connection)
    {
        this.connection = connection;
        this.id = Guid.NewGuid();
    }

    public async Task BeginAsync()
    {
        if (isDisposed)
            throw new ObjectDisposedException(nameof(UnitOfWork));

        if (depth == 0)
        {
            transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable); // Opens a transaction in IMMEDIATE mode.
        }
        depth++;
    }

    public async Task CompleteAsync()
    {
        if (isDisposed) 
            throw new ObjectDisposedException(nameof(UnitOfWork));

        if (depth == 0)
            throw new InvalidOperationException("No transaction is running.");

        depth--;
        if (depth == 0)
        {
            try
            {
                await connection.GetTable<LockEntity>().DeleteAsync(i => i.Bundle == id);
                await transaction!.CommitAsync();
                transaction!.Dispose();
                transaction = null;
                locks.Clear();
            }
            catch (Exception)
            {
                Dispose();
                throw;
            }
        }
    }

    public async Task LockAsync(string key)
    {
        if (isDisposed) 
            throw new ObjectDisposedException(nameof(UnitOfWork));

        if (depth == 0)
            throw new InvalidOperationException("No transaction is running.");

        if (!locks.Contains(key))
        {
            await connection.InsertAsync(new LockEntity()
            {
                Name = key,
                Bundle = id
            });

            locks.Add(key);
        }
    }

    public async Task ResetAsync()
    {
        if (isDisposed) 
            throw new ObjectDisposedException(nameof(UnitOfWork));

        try
        {
            if (transaction != null)
            {
                await transaction.RollbackAsync();
                transaction?.Dispose();
                transaction = null;
            }

            await connection.CloseAsync();
        }
        catch (Exception)
        {
            Dispose();
            throw;
        }

        depth = 0;
        locks.Clear();
    }

    public void Dispose()
    {
        isDisposed = true;
        transaction?.Dispose();
        transaction = null;
    }
}
