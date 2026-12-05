using System.Text.Json;
using Microsoft.Data.Sqlite;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Infrastructure.Persistence;

public sealed class SqliteCaseStore(string connectionString) : IRecoveryCaseStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS recovery_cases (
                id TEXT PRIMARY KEY,
                payment_id TEXT NOT NULL UNIQUE,
                version INTEGER NOT NULL,
                document TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS recovery_events (
                case_id TEXT NOT NULL,
                version INTEGER NOT NULL,
                state TEXT NOT NULL,
                reason TEXT NOT NULL,
                occurred_at TEXT NOT NULL,
                PRIMARY KEY (case_id, version)
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task<RecoveryCase?> FindPaymentAsync(string paymentId, CancellationToken cancellationToken) =>
        FindAsync("payment_id", paymentId, cancellationToken);

    public Task<RecoveryCase?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        FindAsync("id", id.ToString(), cancellationToken);

    public async Task<IReadOnlyList<RecoveryCase>> ListAsync(int offset, int limit, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT document FROM recovery_cases ORDER BY rowid DESC LIMIT $limit OFFSET $offset";
        command.Parameters.AddWithValue("$limit", limit);
        command.Parameters.AddWithValue("$offset", offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var cases = new List<RecoveryCase>();
        while (await reader.ReadAsync(cancellationToken))
        {
            cases.Add(Deserialize(reader.GetString(0)));
        }

        return cases;
    }

    public async Task<bool> InsertAsync(RecoveryCase recoveryCase, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO recovery_cases (id, payment_id, version, document)
            VALUES ($id, $payment, $version, $document)
            ON CONFLICT(payment_id) DO NOTHING
            """;
        AddParameters(command, recoveryCase);
        var inserted = await command.ExecuteNonQueryAsync(cancellationToken) == 1;

        if (inserted)
        {
            await AppendEventAsync(connection, transaction, recoveryCase, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    public async Task SaveAsync(RecoveryCase recoveryCase, int expectedVersion, CancellationToken cancellationToken)
    {
        if (recoveryCase.Version != expectedVersion + 1)
        {
            throw new RecoveryConflictException("A transition must advance exactly one revision.");
        }

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE recovery_cases SET version=$version, document=$document
            WHERE id=$id AND payment_id=$payment AND version=$expected
            """;
        AddParameters(command, recoveryCase);
        command.Parameters.AddWithValue("$expected", expectedVersion);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new RecoveryConflictException("The case was already changed by another request.");
        }

        await AppendEventAsync(connection, transaction, recoveryCase, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<RecoveryCase?> FindAsync(string column, string value, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT document FROM recovery_cases WHERE {column}=$value";
        command.Parameters.AddWithValue("$value", value);
        var document = await command.ExecuteScalarAsync(cancellationToken);
        return document is string json ? Deserialize(json) : null;
    }

    private static void AddParameters(SqliteCommand command, RecoveryCase recoveryCase)
    {
        command.Parameters.AddWithValue("$id", recoveryCase.Id.ToString());
        command.Parameters.AddWithValue("$payment", recoveryCase.Payment.Id);
        command.Parameters.AddWithValue("$version", recoveryCase.Version);
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(recoveryCase));
    }

    private static async Task AppendEventAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        RecoveryCase recoveryCase,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO recovery_events (case_id, version, state, reason, occurred_at)
            VALUES ($id, $version, $state, $reason, $time)
            """;
        command.Parameters.AddWithValue("$id", recoveryCase.Id.ToString());
        command.Parameters.AddWithValue("$version", recoveryCase.Version);
        command.Parameters.AddWithValue("$state", recoveryCase.State.ToString());
        command.Parameters.AddWithValue("$reason", recoveryCase.Reason);
        command.Parameters.AddWithValue("$time", recoveryCase.UpdatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static RecoveryCase Deserialize(string json) =>
        JsonSerializer.Deserialize<RecoveryCase>(json) ?? throw new InvalidDataException("Stored case is incomplete.");
}
