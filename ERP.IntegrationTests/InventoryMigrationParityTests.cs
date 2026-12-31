using ERP.Modules.Inventory.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 3 (plan test bullet: migration parity): the inventory split
/// to a dedicated <c>erp_inventory</c> database must not change the schema's
/// shape or break the read-only verification queries of
/// <c>scripts/verify-inventory-migration.sql</c>.
/// <para>
/// <b>Scope limitation (documented, per the task):</b> true data parity —
/// identical counts/max(Id)/sums between <c>modulo_erp_db.inventory</c> and
/// <c>erp_inventory</c> after the copy procedure — needs the dev databases
/// and cannot run here: the test container builds the inventory schema via
/// <c>InventoryDbContext.Database.MigrateAsync()</c> (migrations, not the
/// copy procedure), and no second container exists in the suite. What IS
/// verifiable against the fixture database, and what this class asserts:
/// <list type="bullet">
/// <item>the MassTransit bus tables (<c>inventory."OutboxMessage"</c>,
/// <c>"OutboxState"</c>, <c>"InboxState"</c>) exist after the fixture
/// migration (the service's outbox wiring depends on them);</item>
/// <item>the three business tables carry identity sequences
/// (<c>pg_get_serial_sequence</c> non-null) and the script's sequence query
/// (incl. <c>pg_sequence_last_value</c>) executes;</item>
/// <item>every read-only SELECT of the verify script runs without error
/// against the test database (the script's absolute aggregates are safe —
/// they never write).</item>
/// </list>
/// The script's stronger post-copy invariant — "sequences must be RESTARTed
/// beyond the copied max(Id)" — is a property of the migrated <c>erp_inventory</c>
/// only and is deliberately NOT asserted here: in the test database rows are
/// inserted by whichever suites ran before, and the invariant is not part of
/// what a migration-built schema guarantees. Read-only queries make these
/// facts independent of test order and of rows left by other classes (the
/// suite runs single-threaded within the collection; deltas are not needed
/// because nothing here writes).
/// </para>
/// </summary>
[Collection("integration")]
public class InventoryMigrationParityTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    /// <summary>
    /// The inventory schema tables the split must keep available. The three
    /// bus tables back the service's outbox persistence (regression-covered
    /// by <see cref="InventoryServiceOutboxFlushTests"/>); the three business
    /// tables are the copy procedure's payload.
    /// </summary>
    private static readonly string[] BusTables = ["OutboxMessage", "OutboxState", "InboxState"];
    private static readonly string[] BusinessTables = ["Warehouses", "Stocks", "StockMovements"];

    private NpgsqlConnection OpenConnection()
    {
        // The fixture's connection string already carries the container
        // password (Testcontainers GetConnectionString); the monolith and the
        // service both point their InventoryDbContext at this one database.
        var connection = new NpgsqlConnection(_fixture.ConnectionString);
        connection.Open();
        return connection;
    }

    [Fact]
    public void BusTables_ExistInInventorySchema_AfterFixtureMigration()
    {
        using var connection = OpenConnection();

        foreach (var table in BusTables)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT to_regclass(@name) IS NOT NULL";
            command.Parameters.AddWithValue("@name", $"inventory.\"{table}\"");

            var exists = Assert.IsType<bool>(command.ExecuteScalar());
            Assert.True(exists,
                $"inventory.\"{table}\" is missing from the schema built by the fixture migration.");
        }
    }

    [Fact]
    public void BusinessTables_HaveIdentitySequences_AndScriptSequenceQueryRuns()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();

        // The verify script's identity-sequence query (last_value included so
        // the exact expression the operators run is exercised here too).
        command.CommandText = """
            SELECT c.relname,
                   pg_get_serial_sequence(
                       'inventory.' || quote_ident(c.relname), 'Id') AS seq,
                   pg_sequence_last_value(
                       pg_get_serial_sequence(
                           'inventory.' || quote_ident(c.relname), 'Id')::regclass
                   ) AS last_value
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'inventory'
              AND c.relkind = 'r'
              AND c.relname IN ('Warehouses', 'Stocks', 'StockMovements')
            ORDER BY c.relname
            """;

        using var reader = command.ExecuteReader();
        var seen = new List<string>();
        while (reader.Read())
        {
            seen.Add(reader.GetString(0));

            // The task's parity bullet: the serial sequence must exist.
            Assert.False(reader.IsDBNull(1),
                $"{reader.GetString(0)} has no identity sequence (pg_get_serial_sequence is null).");

            // last_value may legitimately be NULL until the sequence's first
            // allocation — it is only asserted to be queryable, never that it
            // exceeds max(Id) (that invariant belongs to the post-copy
            // erp_inventory, see the class summary).
            _ = reader.IsDBNull(2);
        }

        Assert.Equal(BusinessTables.OrderBy(t => t, StringComparer.Ordinal), seen);
    }

    [Fact]
    public void VerifyScript_ReadQueries_RunAgainstTheTestDatabase()
    {
        using var connection = OpenConnection();

        // Query 1 of the script: row counts / max Id / quantity sums. The
        // absolute values depend on whatever the suite has inserted, so only
        // the shape is asserted (one row per business table, numeric columns).
        using (var counts = connection.CreateCommand())
        {
            counts.CommandText = """
                SELECT 'Warehouses'     AS tbl, count(*) AS rows, coalesce(max("Id"), 0) AS max_id, NULL::numeric AS sum_quantity FROM inventory."Warehouses"
                UNION ALL
                SELECT 'Stocks',         count(*), coalesce(max("Id"), 0), coalesce(sum("Quantity"), 0) FROM inventory."Stocks"
                UNION ALL
                SELECT 'StockMovements', count(*), coalesce(max("Id"), 0), coalesce(sum("Quantity"), 0) FROM inventory."StockMovements"
                ORDER BY tbl
                """;

            using var reader = counts.ExecuteReader();
            var tables = new List<string>();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
                Assert.False(reader.IsDBNull(1)); // rows
                Assert.False(reader.IsDBNull(2)); // max_id
                if (!reader.IsDBNull(3))
                    Assert.True(reader.GetDecimal(3) >= 0m); // sum_quantity
            }
            Assert.Equal(BusinessTables.OrderBy(t => t, StringComparer.Ordinal), tables);
        }

        // Query 3 of the script: per-(warehouse, item) stock checksum dump.
        // Read-only and data-dependent — executing it is the assertion.
        using (var checksum = connection.CreateCommand())
        {
            checksum.CommandText = """
                SELECT "WarehouseId", "ItemId", "Quantity"
                FROM inventory."Stocks"
                ORDER BY "WarehouseId", "ItemId"
                """;
            using var reader = checksum.ExecuteReader();
            while (reader.Read()) { /* dump executes cleanly */ }
        }

        // Query 4 of the script: movement aggregate per type. Same rule.
        using (var aggregate = connection.CreateCommand())
        {
            aggregate.CommandText = """
                SELECT "Type", count(*) AS rows, coalesce(sum("Quantity"), 0) AS sum_quantity,
                       coalesce(min("CreatedAt"), NULL) AS first_created,
                       coalesce(max("CreatedAt"), NULL) AS last_created
                FROM inventory."StockMovements"
                GROUP BY "Type"
                ORDER BY "Type"
                """;
            using var reader = aggregate.ExecuteReader();
            while (reader.Read()) { /* aggregate executes cleanly */ }
        }
    }
}