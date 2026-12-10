using Microsoft.AspNetCore.Mvc.Rendering;

namespace Platform.Web.Models.ViewModels;

/// <summary>Personeller sayfası: departman filtresi + personel listesi.</summary>
public class PersonellerSayfaViewModel
{
    // Departmansız personeli seçmek için kullanılan özel filtre değeri (gerçek departman Id'leri 1'den başlar).
    public const int DepartmansizFiltre = 0;

    // null = tüm departmanlar, 0 = departmanı atanmamış personel, diğerleri = departman Id.
    public int? SeciliDepartmanId { get; set; }

    // Seçili departmanın adı (başlıkta gösterilir). Filtre yoksa boş.
    public string? SeciliDepartmanAdi { get; set; }

    public List<SelectListItem> Departmanlar { get; set; } = new();

    public List<PersonelListeViewModel> Personeller { get; set; } = new();
}
