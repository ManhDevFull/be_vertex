using System.Threading.Tasks;
using be_dotnet_ecommerce1.Dtos;
using be_dotnet_ecommerce1.Model;
using dotnet.Dtos;
using dotnet.Dtos.admin;

namespace be_dotnet_ecommerce1.Service.IService
{
  public interface ICategoryService
  {
    public List<CategoryAdminDTO> getCategoryAdmin();
    public List<BrandOptionDTO> getBrandByCate(int? categoryId);
    public Task<CategoryAdminDTO> CreateCategoryAsync(CategoryCreateRequest request);
    public Task<CategoryAdminDTO?> UpdateCategoryAsync(int categoryId, CategoryUpdateRequest request);
    public Task<bool> DeleteCategoryAsync(int categoryId);
    public Task<List<V_CategoryDTO>> getAllCategory();
    public Task<ICollection<CategoryDTO>> getCategoriesParent();
  }
}
