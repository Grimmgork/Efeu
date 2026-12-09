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

namespace Efeu.Integration.Sqlite;

internal class UnitOfWork : IEfeuUnitOfWork, IAsyncDisposable, IDisposable
{
    private readonly Guid id;
    private readonly DataConnection connection;
    private readonly SQLiteConnection sqliteConnection;

    private DbTransaction? transaction;
    private HashSet<string> locks = new HashSet<string>();
    private int depth;

    public UnitOfWork(DataConnection connection, SQLiteConnection sqliteConnection)
    {
        this.connection = connection;
        this.sqliteConnection = sqliteConnection;
        this.id = Guid.NewGuid();
    }

    public async Task BeginAsync()
    {
        if (depth == 0)
        {
            if (sqliteConnection.State != ConnectionState.Open)
                await sqliteConnection.OpenAsync();

            transaction = await sqliteConnection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        }
        depth++;
    }

    public async Task CompleteAsync()
    {
        if (depth == 0)
            throw new InvalidOperationException("No transaction is running.");

        depth--;
        if (depth == 0)
        {
            if (transaction != null)
            {
                try
                {
                    // Create a command with the active transaction to delete locks
                    using var command = sqliteConnection.CreateCommand();
                    command.Transaction = (SQLiteTransaction)transaction;
                    command.CommandText = "DELETE FROM \"efeu\".\"Lock\" WHERE \"Bundle\" = @Bundle";

                    var param = command.CreateParameter();
                    param.ParameterName = "@Bundle";
                    param.Value = id;
                    command.Parameters.Add(param);

                    await command.ExecuteNonQueryAsync();
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
                finally
                {
                    await transaction.DisposeAsync();
                    transaction = null;
                    locks.Clear();
                }
            }
        }
    }

    public async Task LockAsync(string key)
    {
        if (depth == 0)
            throw new InvalidOperationException("No transaction is running.");

        if (locks.Contains(key))
            return;

        // Insert lock directly using a command with the active transaction
        using var command = sqliteConnection.CreateCommand();
        command.Transaction = transaction != null ? (SQLiteTransaction)transaction : null;
        command.CommandText = "INSERT INTO \"efeu\".\"Lock\" (\"Name\", \"Bundle\") VALUES (@Name, @Bundle)";

        var nameParam = command.CreateParameter();
        nameParam.ParameterName = "@Name";
        nameParam.Value = key;
        command.Parameters.Add(nameParam);

        var bundleParam = command.CreateParameter();
        bundleParam.ParameterName = "@Bundle";
        bundleParam.Value = id.ToString("D");
        command.Parameters.Add(bundleParam);

        await command.ExecuteNonQueryAsync();
        locks.Add(key);
    }

    public async Task ResetAsync()
    {
        if (transaction != null)
        {
            try
            {
                await transaction.RollbackAsync();
            }
            catch
            {
                // Ignore rollback errors
            }
            finally
            {
                await transaction.DisposeAsync();
                transaction = null;
            }
        }
        depth = 0;
        locks.Clear();
        await sqliteConnection.CloseAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await ResetAsync();
    }

    public void Dispose()
    {
        // Fallback for sync disposal - attempt graceful shutdown
        // Note: This cannot call async ResetAsync(), so we do minimal cleanup
        if (transaction != null)
        {
            try
            {
                transaction.Rollback();
            }
            catch
            {
                // Ignore rollback errors during sync disposal
            }
            finally
            {
                transaction.Dispose();
                transaction = null;
            }
        }
        depth = 0;
        locks.Clear();
    }
}
