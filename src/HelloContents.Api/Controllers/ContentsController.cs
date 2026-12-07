using HelloContents.Api.Models;
using HelloContents.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace HelloContents.Api.Controllers;

[ApiController]
[Route("api/contents")]
public sealed class ContentsController(SubscribedContentsService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ContentsResponse>> Get([FromQuery(Name = "ln_sku")] string? lnSku,
        CancellationToken cancellationToken)
    {
        // 返回的是数据对象，之后仍要经过 Result Filter 和结果执行。
        return Ok(await service.GetAsync(lnSku!, cancellationToken));
    }
}
