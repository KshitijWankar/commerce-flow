using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace CommerceFlow.Deployment;

internal static class DatabaseSnapshot
{
    internal sealed record Table(string Schema, string Name, long Rows, string HmacSha256);
    internal sealed record Owner(string Name, string Database, IReadOnlyList<Table> Tables);
    internal static async Task<Owner> Capture(string owner, string connection, byte[] key)
    {
        await using var client = new SqlConnection(connection); await client.OpenAsync();
        var tables = new List<(string Schema, string Name)>();
        await using (var list = new SqlCommand("SELECT s.name,t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.is_ms_shipped=0 ORDER BY s.name,t.name", client))
        await using (var reader = await list.ExecuteReaderAsync())
            while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        if (tables.Count == 0) throw new InvalidOperationException("An empty database is not recovery evidence.");
        var results = new List<Table>();
        foreach (var (schema, table) in tables)
        {
            static string Quote(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
            var columns = new List<string>();
            await using (var index = new SqlCommand("SELECT c.name FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id WHERE i.is_primary_key=1 AND i.object_id=OBJECT_ID(@name) ORDER BY ic.key_ordinal", client))
            {
                index.Parameters.AddWithValue("@name", Quote(schema) + "." + Quote(table));
                await using var reader = await index.ExecuteReaderAsync();
                while (await reader.ReadAsync()) columns.Add(Quote(reader.GetString(0)));
            }
            if (columns.Count == 0) throw new InvalidOperationException("Recovery hashing requires a deterministic primary key order.");
            using var hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
            await using var command = new SqlCommand($"SELECT * FROM {Quote(schema)}.{Quote(table)} ORDER BY {string.Join(',', columns)}", client) { CommandTimeout = 180 };
            await using var rows = await command.ExecuteReaderAsync();
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(Enumerable.Range(0, rows.FieldCount).Select(rows.GetName).ToArray()));
            long count = 0;
            while (await rows.ReadAsync())
            {
                // Raw rows (including Identity/reset fields) never leave process memory.
                var values = new object?[rows.FieldCount];
                for (var i = 0; i < values.Length; i++) values[i] = rows.IsDBNull(i) ? null : rows.GetValue(i);
                hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(values)); hash.AppendData(Encoding.UTF8.GetBytes("\n")); count++;
            }
            results.Add(new(schema, table, count, Convert.ToHexString(hash.GetHashAndReset())));
        }
        return new(owner, client.Database, results);
    }
}
