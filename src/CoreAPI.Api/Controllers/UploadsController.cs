using CoreAPI.Application.Features.Uploads;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoreAPI.Api.Controllers;

/// <summary>Images from the app: stored in S3, tracked in the database. Send multipart/form-data with a "file" part (JPEG or PNG, up to 5 MB).</summary>
[Authorize, Route("api/uploads")]
public sealed class UploadsController(IUploadService uploads) : ApiControllerBase
{
    [HttpPost, Consumes("multipart/form-data"), RequestSizeLimit(6_000_000)]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        return Respond(await uploads.UploadAsync(stream, file.FileName, file.Length, ct),
            u => CreatedAtAction(nameof(Get), new { id = u.Id }, u));
    }

    /// <summary>Returns the upload with a fresh temporary download link.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct) => Respond(await uploads.GetAsync(id, ct));

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct) => Respond(await uploads.DeleteAsync(id, ct));
}
