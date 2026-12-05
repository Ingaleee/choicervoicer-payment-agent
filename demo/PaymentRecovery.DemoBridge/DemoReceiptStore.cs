using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PaymentRecovery.Application.Ports;

namespace PaymentRecovery.DemoBridge;

public sealed class DemoReceiptStore(DemoBridgeOptions options)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = options.DatabasePath
    }.ToString();

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath))!);
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS demo_receipts (
                operation_id TEXT PRIMARY KEY,
                order_id TEXT NOT NULL UNIQUE,
                payload TEXT NOT NULL,
                receipt_id TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<DemoReceipt?> QueueAsync(CrmMessage message, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(message, JsonOptions);
        var operationId = message.OperationId.ToString();
        var receiptId = "demo-" + operationId;
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO demo_receipts(operation_id, order_id, payload, receipt_id, created_at)
            VALUES($operation, $order, $payload, $receipt, $created)
            ON CONFLICT DO NOTHING;
            """;
        insert.Parameters.AddWithValue("$operation", operationId);
        insert.Parameters.AddWithValue("$order", message.OrderId);
        insert.Parameters.AddWithValue("$payload", payload);
        insert.Parameters.AddWithValue("$receipt", receiptId);
        insert.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        await insert.ExecuteNonQueryAsync(cancellationToken);

        await using var lookup = connection.CreateCommand();
        lookup.Transaction = transaction;
        lookup.CommandText = "SELECT payload, receipt_id FROM demo_receipts WHERE operation_id = $operation;";
        lookup.Parameters.AddWithValue("$operation", operationId);
        await using var reader = await lookup.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.GetString(0) != payload)
        {
            return null;
        }

        var receipt = new DemoReceipt(message.OperationId, reader.GetString(1));
        await reader.DisposeAsync();
        await transaction.CommitAsync(cancellationToken);
        return receipt;
    }

    public async Task<DemoReceipt?> FindAsync(Guid operationId, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT receipt_id FROM demo_receipts WHERE operation_id = $operation;";
        command.Parameters.AddWithValue("$operation", operationId.ToString());
        var receiptId = await command.ExecuteScalarAsync(cancellationToken) as string;
        return receiptId is null ? null : new DemoReceipt(operationId, receiptId);
    }
}
