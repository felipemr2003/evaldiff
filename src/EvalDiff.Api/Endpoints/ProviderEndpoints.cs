using EvalDiff.Application.Providers;

namespace EvalDiff.Api.Endpoints;

public sealed class ProviderEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/providers")
            .WithTags("Providers");

        group.MapGet("/", ListProviders)
            .WithName("ListLlmProviders")
            .Produces<ProviderCatalogDto>(StatusCodes.Status200OK);
    }

    private static IResult ListProviders(ILlmClientFactory clientFactory) =>
        Results.Ok(new ProviderCatalogDto(clientFactory.ListProviders()));
}
