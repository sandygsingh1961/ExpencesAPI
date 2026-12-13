using System.ComponentModel.DataAnnotations;
using CoreAPI.Application.Common;
using CoreAPI.Application.Features.Records;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoreAPI.Api.Controllers;

/// <summary>Every form in the app saves its entries here; a form is identified by its key.</summary>
[Authorize, Route("api/records")]
public sealed class RecordsController(IRecordService records) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery, Required] string key, CancellationToken ct) => Respond(await records.ListAsync(key, ct));

    [HttpPost]
    public async Task<IActionResult> Create(CreateRecordRequest request, CancellationToken ct) =>
        Respond(await records.CreateAsync(request, ct), r => CreatedAtAction(nameof(List), new { key = r.Key }, r));

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, UpdateRecordRequest request, CancellationToken ct) => Respond(await records.UpdateAsync(id, request, ct));

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) => Respond(await records.DeleteAsync(id, ct));

    /// <summary>Removes every entry of one form.</summary>
    [HttpDelete]
    public async Task<IActionResult> DeleteAll([FromQuery, Required] string key, CancellationToken ct) => Respond(await records.DeleteByKeyAsync(key, ct));
}
