using System.ComponentModel.DataAnnotations;
using CoreAPI.Application.Features.Items;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoreAPI.Api.Controllers;

/// <summary>Vehicles, flats, family members and children. An id such as "m-self" exists in two menus, so PUT/DELETE also take ?menu=.</summary>
[Authorize, Route("api/items")]
public sealed class ItemsController(IItemService items) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery, Required] string menu, CancellationToken ct) => Respond(await items.ListAsync(menu, ct));

    [HttpPost]
    public async Task<IActionResult> Create(CreateItemRequest request, CancellationToken ct) =>
        Respond(await items.CreateAsync(request, ct), i => CreatedAtAction(nameof(List), new { menu = i.Menu }, i));

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromQuery, Required] string menu, UpdateItemRequest request, CancellationToken ct) =>
        Respond(await items.UpdateAsync(menu, id, request, ct));

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id, [FromQuery, Required] string menu, CancellationToken ct) => Respond(await items.DeleteAsync(menu, id, ct));
}
