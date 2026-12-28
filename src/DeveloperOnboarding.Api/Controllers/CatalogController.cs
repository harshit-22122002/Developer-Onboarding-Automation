using DeveloperOnboarding.Shared;
using Microsoft.AspNetCore.Mvc;

namespace DeveloperOnboarding.Api.Controllers;

[ApiController]
[Route("api")]
public class CatalogController : ControllerBase
{
    [HttpGet("catalog")]
    public IActionResult Catalog() => Ok(new
    {
        software = SoftwareCatalog.Software.Select(software => new
        {
            software.Key,
            software.Name,
            software.ApprovedSource,
            software.SideBySide,
            available = software.Available is { } available
                ? new { available.Oldest, available.Newest, available.Majors, description = available.Describe() }
                : null
        }),
        settings = SoftwareCatalog.Settings,
        versionRules = VersionRules.All,
        dependencyTypes = DependencyTypes.All,
        dependencyManagers = DependencyTypes.Managers.Select(manager => new
        {
            type = manager.Type,
            label = manager.Label,
            file = manager.DependencyFile
        })
    });
}
