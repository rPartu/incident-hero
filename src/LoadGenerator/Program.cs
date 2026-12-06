using LoadGenerator;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.Configure<LoadOptions>(builder.Configuration.GetSection("Load"));

// "https+http://payments-api" is a service discovery name; see payments-api's Program.cs for why.
// ServiceDefaults gives every client the standard resilience handler, which retries 5xx responses
// and opens a circuit breaker after repeated failures. Retries would send more than the configured
// rate and an open breaker would stop sending, so this client removes it: one tick, one request.
// RemoveAllResilienceHandlers is marked experimental, but it is the only supported way to opt one
// client out of the ServiceDefaults handler.
#pragma warning disable EXTEXP0001
builder.Services.AddHttpClient<PaymentSender>(client => client.BaseAddress = new Uri("https+http://payments-api"))
    .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
builder.Services.AddHostedService<LoadGeneratorService>();

builder.Build().Run();
