using Microsoft.AspNetCore.Mvc;
using NotifyService.Repositories;

namespace NotifyService.Controllers;

[ApiController]
[Route("/[controller]")]
public class NotificationsController : ControllerBase
{
    private const int DefaultTake = 100;
    private const int MaxTake = 200;
    private readonly INotifyRepository _repository;

    public NotificationsController(INotifyRepository repository)
    {
        _repository = repository;
    }

    [HttpGet("list")]
    public async Task<IActionResult> GetLatest([FromQuery] int skip = 0, [FromQuery] int? take = null)
    {
        // skip: so notify da hien thi (bao gom ca cac notify realtime); take: so record muon lay tiep
        var pageSize = take ?? DefaultTake;
        pageSize = Math.Min(pageSize, MaxTake);
        if (skip < 0) skip = 0;

        var data = await _repository.GetPagedAsync(skip, pageSize);
        return Ok(new
        {
            skip,
            take = pageSize,
            items = data
        });
    }
}
