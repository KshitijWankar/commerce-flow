using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RabbitMQ.Client;

// Isolated acceptance probe only. No new business identities or payloads are manufactured.
// Original, already committed SQL outbox bodies stay in the private input directory.
try
{
    const string input = "/probe";
    var run = File.ReadAllText(input + "/run-id").Trim();
    if (!Regex.IsMatch(run, "^[a-f0-9]{32}$")) throw new InvalidOperationException();
    using var ca = X509CertificateLoader.LoadCertificateFromFile(input + "/ca.crt");
    using var trust = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
    trust.Open(OpenFlags.ReadWrite); trust.Add(ca);
    var uri = new Uri(File.ReadAllText(input + "/broker-uri").Trim());
    if (uri.Scheme != "amqps" || uri.Host != "rabbitmq" || uri.Port != 5671 || uri.AbsolutePath != "/cf_demo")
        throw new InvalidOperationException();
    var factory = new ConnectionFactory { Uri = uri, AutomaticRecoveryEnabled = false };
    await using var connection = await factory.CreateConnectionAsync();
    await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(
        publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
    using var messages = JsonDocument.Parse(File.ReadAllText(input + "/messages.json"));
    var owners = new HashSet<string>(["ordering", "inventory", "payments"]);
    var count = 0;
    foreach (var row in messages.RootElement.EnumerateArray())
    {
        var body = row.GetProperty("Body").GetString() ?? throw new InvalidOperationException();
        using var parsed = JsonDocument.Parse(body);
        var message = parsed.RootElement;
        var producer = message.GetProperty("Producer").GetString()!;
        var destination = message.GetProperty("Destination").GetString()!;
        if (!owners.Contains(producer) || !owners.Contains(destination)) throw new InvalidOperationException();
        var id = message.GetProperty("MessageId").GetGuid();
        var order = message.GetProperty("OrderId").GetGuid();
        var properties = new BasicProperties {
            ContentType = "application/json", DeliveryMode = DeliveryModes.Persistent,
            MessageId = id.ToString("N"), CorrelationId = order.ToString("N"), Type = "commerce.v1",
            Headers = new Dictionary<string, object?> { ["attempt"] = 0 }
        };
        // Publisher confirms and mandatory routing prevent a false replay claim.
        await channel.BasicPublishAsync("cf." + producer + ".v1", destination, true,
            properties, Encoding.UTF8.GetBytes(body));
        count++;
    }
    if (count == 0) throw new InvalidOperationException();
    Console.WriteLine(JsonSerializer.Serialize(new { PublishedOriginalMessages = count, Confirmed = true,
        NormalTlsValidation = true, RunId = run, BusinessEffectsVerified = false }));
}
catch (Exception error)
{
    Console.Error.WriteLine("Replay probe failed (" + error.GetType().Name + "); private details omitted.");
    Environment.ExitCode = 1;
}
