using System.Net;

namespace IncidentHero.Agent.Tests.Support;

// Answers every request with the _next canned response, and keeps the requests it was sent.
public sealed class FakeHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
{
    private int _next;

    public List<Uri> Requests { get; } = [];
    public List<string> Bodies { get; } = [];

    public static HttpClient Client(FakeHandler handler) => new(handler) { BaseAddress = new Uri("http://grafana.test:3000") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
        var (status, body) = responses[Math.Min(_next++, responses.Length - 1)];
        return new HttpResponseMessage(status) { Content = new StringContent(body) };
    }
}
