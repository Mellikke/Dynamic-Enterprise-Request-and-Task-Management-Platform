using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Platform.Web.Models.Enums;

namespace Platform.Web.Models.ViewModels;

/// <summary>Görev durum ve önceliklerinin ekranda görünen Türkçe adları ve rozet sınıfları.</summary>
public static class GorevEtiketleri
{
    /// <summary>Durumların ekranda (sekme, filtre, açılır liste) gösterilme sırası.</summary>
    public static readonly TaskItemStatus[] SiraliDurumlar =
    {
        TaskItemStatus.Pending,
        TaskItemStatus.InProgress,
        TaskItemStatus.AwaitingApproval,
        TaskItemStatus.Completed
    };

    public static string Durum(TaskItemStatus durum) => durum switch
    {
        TaskItemStatus.Pending => "Bekliyor",
        TaskItemStatus.InProgress => "Devam Ediyor",
        TaskItemStatus.AwaitingApproval => "Onay Bekliyor",
        TaskItemStatus.Completed => "Tamamlandı",
        _ => durum.ToString()
    };

    public static string DurumRozeti(TaskItemStatus durum) => durum switch
    {
        TaskItemStatus.Pending => "rozet-bekliyor",
        TaskItemStatus.InProgress => "rozet-devam",
        TaskItemStatus.AwaitingApproval => "rozet-onay",
        TaskItemStatus.Completed => "rozet-tamam",
        _ => string.Empty
    };

    // Bir kişinin kendi payındaki durumu (TaskAssignment.Status). Completed burada "payını bitirdi" demektir.
    public static string KisiDurumu(TaskItemStatus durum) => durum switch
    {
        TaskItemStatus.Pending => "Başlamadı",
        TaskItemStatus.InProgress => "Çalışıyor",
        TaskItemStatus.Completed => "Bitirdi",
        _ => durum.ToString()
    };

    public static string KisiDurumRozeti(TaskItemStatus durum) => durum switch
    {
        TaskItemStatus.Pending => "rozet-bekliyor",
        TaskItemStatus.InProgress => "rozet-devam",
        TaskItemStatus.Completed => "rozet-tamam",
        _ => string.Empty
    };

    public static string Oncelik(TaskPriority oncelik) => oncelik switch
    {
        TaskPriority.Low => "Düşük",
        TaskPriority.Medium => "Orta",
        TaskPriority.High => "Yüksek",
        _ => oncelik.ToString()
    };

    public static string OncelikRozeti(TaskPriority oncelik) => oncelik switch
    {
        TaskPriority.Low => "rozet-oncelik-dusuk",
        TaskPriority.Medium => "rozet-oncelik-orta",
        TaskPriority.High => "rozet-oncelik-yuksek",
        _ => string.Empty
    };

    /// <summary>
    /// Bitiş tarihi geçmiş ve henüz bitirilmemiş görev. Onaya gönderilmiş görev gecikmiş sayılmaz
    /// (çalışan işini teslim etmiştir; yönetici reddederse tekrar "Devam Ediyor" olur ve yine gecikmiş görünür).
    /// </summary>
    public static bool Gecikmis(TaskItemStatus durum, DateTime? bitisTarihi) =>
        durum != TaskItemStatus.Completed && durum != TaskItemStatus.AwaitingApproval
        && bitisTarihi.HasValue && bitisTarihi.Value.Date < DateTime.Today;

    /// <summary>Gün olarak tutulan tarihler (başlangıç / bitiş).</summary>
    public static string Tarih(DateTime? tarih) => tarih?.ToString("dd.MM.yyyy") ?? "—";

    /// <summary>Veritabanında UTC tutulan zamanları yerel saate çevirip gösterir.</summary>
    public static string Zaman(DateTime? utc) => utc.HasValue
        ? DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm")
        : "—";
}

/// <summary>Listelerde ve detay sayfasında kullanılan tek görev satırı.</summary>
public class GorevSatiri
{
    public int Id { get; set; }
    public string Baslik { get; set; } = string.Empty;
    public string? Aciklama { get; set; }
    public TaskItemStatus Durum { get; set; }
    public TaskPriority Oncelik { get; set; }
    public DateTime? BaslangicTarihi { get; set; }
    public DateTime? BitisTarihi { get; set; }
    public DateTime OlusturmaTarihi { get; set; }
    public DateTime? TamamlanmaTarihi { get; set; }
    public string OlusturanAdi { get; set; } = string.Empty;
    public string? DepartmanAdi { get; set; }
    public List<string> Atananlar { get; set; } = new();

    // Göreve atanan kişiler; her birinin payı ve kendi durumu.
    public List<AtamaSatiri> Kisiler { get; set; } = new();

    public bool Gecikmis => GorevEtiketleri.Gecikmis(Durum, BitisTarihi);

    // "2/3 kişi bitirdi" gibi ilerleme bilgisi.
    public int BitirenSayisi => Kisiler.Count(k => k.Durum == TaskItemStatus.Completed);
}

/// <summary>Bir görevdeki tek kişinin payı ve durumu.</summary>
public class AtamaSatiri
{
    public int CalisanId { get; set; }
    public string AdSoyad { get; set; } = string.Empty;
    public string? Pay { get; set; }
    public TaskItemStatus Durum { get; set; }
    public DateTime? BitirmeZamani { get; set; }
}

/// <summary>Görev formunda seçilebilecek çalışan.</summary>
public class CalisanSecenegi
{
    public int Id { get; set; }
    public string AdSoyad { get; set; } = string.Empty;
    public string Eposta { get; set; } = string.Empty;

    // Göreve daha önce atanmış ama artık departmanda olmayan / pasif kişi.
    public bool DepartmanDisi { get; set; }
}

/// <summary>Yöneticinin görev oluşturma ve düzenleme formu.</summary>
public class GorevFormViewModel : IValidatableObject
{
    // Yeni görevde boştur; düzenlemede görevin Id'si.
    public int? Id { get; set; }

    [Display(Name = "Başlık")]
    [Required(ErrorMessage = "Başlık zorunludur.")]
    [StringLength(150, MinimumLength = 3, ErrorMessage = "Başlık 3 ile 150 karakter arasında olmalıdır.")]
    public string Baslik { get; set; } = string.Empty;

    [Display(Name = "Açıklama")]
    [StringLength(1000, ErrorMessage = "Açıklama en fazla 1000 karakter olabilir.")]
    public string? Aciklama { get; set; }

    [Display(Name = "Öncelik")]
    public TaskPriority Oncelik { get; set; } = TaskPriority.Medium;

    // Sadece düzenleme ekranında gösterilir.
    [Display(Name = "Durum")]
    public TaskItemStatus Durum { get; set; } = TaskItemStatus.Pending;

    [Display(Name = "Başlangıç Tarihi")]
    [DataType(DataType.Date)]
    public DateTime? BaslangicTarihi { get; set; }

    [Display(Name = "Bitiş Tarihi")]
    [DataType(DataType.Date)]
    public DateTime? BitisTarihi { get; set; }

    [Display(Name = "Atanacak Çalışanlar")]
    public List<int> AtananIdler { get; set; } = new();

    // Kişiye özel görev ("sen şunu yap"): anahtar çalışan Id'si. Formda KisiGorevleri[5] adıyla gelir.
    // Boş bırakılırsa kişi görevin tamamından sorumludur. Seçilmemiş kişilerin değerleri dikkate alınmaz.
    public Dictionary<int, string?> KisiGorevleri { get; set; } = new();

    // Aşağıdakiler formdan gelmez; controller ekranı göstermeden önce doldurur.
    [ValidateNever]
    public List<CalisanSecenegi> Calisanlar { get; set; } = new();

    [ValidateNever]
    public string DepartmanAdi { get; set; } = string.Empty;

    public bool YeniGorev => Id is null;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (BaslangicTarihi.HasValue && BitisTarihi.HasValue && BitisTarihi.Value.Date < BaslangicTarihi.Value.Date)
        {
            yield return new ValidationResult(
                "Bitiş tarihi başlangıç tarihinden önce olamaz.", new[] { nameof(BitisTarihi) });
        }

        if (AtananIdler.Count == 0)
        {
            yield return new ValidationResult(
                "Görevi en az bir çalışana atamalısınız.", new[] { nameof(AtananIdler) });
        }

        if (KisiGorevleri.Any(k => AtananIdler.Contains(k.Key) && (k.Value?.Trim().Length ?? 0) > 1000))
        {
            yield return new ValidationResult(
                "Kişiye özel görev en fazla 1000 karakter olabilir.", new[] { nameof(KisiGorevleri) });
        }
    }
}

/// <summary>Yöneticinin departman görev listesi.</summary>
public class GorevListeViewModel
{
    public string DepartmanAdi { get; set; } = string.Empty;
    public TaskItemStatus? DurumFiltresi { get; set; }
    public int? CalisanFiltresi { get; set; }
    public bool SadeceGeciken { get; set; }
    public List<CalisanSecenegi> Calisanlar { get; set; } = new();
    public List<GorevSatiri> Gorevler { get; set; } = new();
}

/// <summary>Yöneticinin "Çalışanlarım" ekranındaki bir satır.</summary>
public class CalisanOzetSatiri
{
    public int Id { get; set; }
    public string AdSoyad { get; set; } = string.Empty;
    public string Eposta { get; set; } = string.Empty;
    public int AcikGorev { get; set; }
    public int GecikenGorev { get; set; }
    public int TamamlananGorev { get; set; }
}

/// <summary>Yönetici ana sayfası.</summary>
public class YoneticiPanelViewModel
{
    public string DepartmanAdi { get; set; } = string.Empty;
    public int CalisanSayisi { get; set; }
    public int Bekleyen { get; set; }
    public int DevamEden { get; set; }
    public int OnayBekleyen { get; set; }
    public int Tamamlanan { get; set; }
    public int Geciken { get; set; }
    public List<GorevSatiri> YaklasanGorevler { get; set; } = new();
}

/// <summary>Çalışanın "Görevlerim" ekranı.</summary>
public class CalisanGorevlerimViewModel
{
    // Giriş yapan çalışanın Id'si; görev satırlarında kendi payını bulmak için.
    public int CalisanId { get; set; }

    public int Bekleyen { get; set; }
    public int DevamEden { get; set; }
    public int OnayBekleyen { get; set; }
    public int Tamamlanan { get; set; }
    public int Geciken { get; set; }
    public TaskItemStatus? DurumFiltresi { get; set; }
    public List<GorevSatiri> Gorevler { get; set; } = new();
}
