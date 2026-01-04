using Microsoft.SemanticKernel;
using be.Service.IService;
using dotnet.Dtos;

namespace dotnet.AI;

public class ProductAdvisorPlugin
{
    private readonly IProductService _productService;

    public ProductAdvisorPlugin(IProductService productService)
    {
        _productService = productService;
    }

    [KernelFunction]
    public async Task<IEnumerable<ProductFilterDTO>> FindPhonesAsync(
        decimal budget,
        int take = 5,
        string? need = null)
    {
        return await _productService.GetPhonesByBudgetAsync(budget, take, need);
    }
}
