using DeveloperOnboarding.Agent;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHttpClient("Api", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5003");
});
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
