using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Kinda.Licensing;

using var httpClient = new HttpClient(new RevocationListHandler());
var rule = new HttpLicenseRevocationRule(httpClient, new Uri("https://revocations.example/list"));
await rule.ValidateAsync(new LicenseCriteria { Id = Guid.NewGuid() });

sealed class RevocationListHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = new StringContent("[]")
        });
}
