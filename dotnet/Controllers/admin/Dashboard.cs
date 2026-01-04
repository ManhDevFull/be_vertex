using System.Threading;
using System.Threading.Tasks;
using dotnet.Service.IService;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace dotnet.Controllers.admin
{
  [Route("admin/[controller]")]
  [ApiController]
  public class DashboardController : ControllerBase
  {
    private readonly IAdminDashboardService _service;

    public DashboardController(IAdminDashboardService service)
    {
      _service = service;
    }

    [HttpGet("summary")]
    [Authorize(Roles = "0")]
    public async Task<IActionResult> GetSummary(CancellationToken cancellationToken)
    {
      var summary = await _service.GetSummaryAsync(cancellationToken);

      return Ok(new
      {
        status = 200,
        data = summary,
        message = "Success"
      });
    }
  }
}
