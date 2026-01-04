using System.Threading;
using System.Threading.Tasks;
using dotnet.Dtos.admin;

namespace dotnet.Service.IService
{
  public interface IAdminDashboardService
  {
    Task<AdminDashboardSummaryDTO> GetSummaryAsync(CancellationToken cancellationToken = default);
    Task InvalidateSummaryAsync(CancellationToken cancellationToken = default);
  }
}
