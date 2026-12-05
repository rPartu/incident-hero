using RabbitMQ.Client;
using SettlementWorker.Clients;
using SettlementWorker.Messaging;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddRabbitMQClient("rabbitmq");

// "https+http://ledger-api" is a service discovery name; see payments-api's Program.cs for why.
builder.Services.AddHttpClient<LedgerClient>(client => client.BaseAddress = new Uri("https+http://ledger-api"));
builder.Services.AddHostedService<SettlementConsumer>();

var host = builder.Build();

await SettlementTopology.DeclareAsync(host.Services.GetRequiredService<IConnection>());

host.Run();
