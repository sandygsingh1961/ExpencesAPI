using CoreAPI.Application.Features.Menus;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoreAPI.Api.Controllers;

/// <summary>The menus the user added and the renames/hides of built-in menus and sections.</summary>
[Authorize, Route("api/menus")]
public sealed class MenusController(IMenuService menus) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Respond(await menus.ListAsync(ct));

    [HttpPost]
    public async Task<IActionResult> Create(CreateMenuRequest request, CancellationToken ct) =>
        Respond(await menus.CreateAsync(request, ct), m => CreatedAtAction(nameof(List), m));

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, UpdateMenuRequest request, CancellationToken ct) => Respond(await menus.UpdateAsync(id, request, ct));

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, CancellationToken ct) => Respond(await menus.DeleteAsync(id, ct));
}
