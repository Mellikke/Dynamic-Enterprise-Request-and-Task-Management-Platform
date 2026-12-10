using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Platform.Web.Data;
using Platform.Web.Models;
using Platform.Web.Models.Enums;
using Platform.Web.Models.ViewModels;

namespace Platform.Web.Controllers;

// Yönetici, sadece yönettiği departmanın çalışanlarını ve görevlerini görür.
// Bir yönetici yalnızca bir departmanı yönetir (Departments.ManagerId tekil).
[Authorize(Roles = "Yonetici")]
public class YoneticiController : Controller
{
    private const string EpostaCakismaMesaji = "Bu e-posta adresiyle kayıtlı bir personel zaten var.";

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<Employee> _hasher;

    public YoneticiController(AppDbContext db, IPasswordHasher<Employee> hasher)
    {
        _db = db;
        _hasher = hasher;
    }

    private int MevcutKullaniciId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // ---------------- Ana sayfa ----------------

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var bugun = DateTime.Today;
        var gorevler = _db.Tasks.AsNoTracking().Where(t => t.DepartmentId == departman.Id);

        var model = new YoneticiPanelViewModel
        {
            DepartmanAdi = departman.Name,
            CalisanSayisi = await DepartmanCalisanlari(departman.Id).CountAsync(),
            Bekleyen = await gorevler.CountAsync(t => t.Status == TaskItemStatus.Pending),
            DevamEden = await gorevler.CountAsync(t => t.Status == TaskItemStatus.InProgress),
            OnayBekleyen = await gorevler.CountAsync(t => t.Status == TaskItemStatus.AwaitingApproval),
            Tamamlanan = await gorevler.CountAsync(t => t.Status == TaskItemStatus.Completed),
            Geciken = await gorevler.CountAsync(t =>
                t.Status != TaskItemStatus.Completed && t.Status != TaskItemStatus.AwaitingApproval
                && t.DueDate != null && t.DueDate < bugun),
            YaklasanGorevler = await gorevler
                .Where(t => t.Status != TaskItemStatus.Completed)
                .VarsayilanSira()
                .Take(5)
                .SatirlaraDonusturAsync()
        };

        return View(model);
    }

    // ---------------- Çalışanlarım ----------------

    [HttpGet]
    public async Task<IActionResult> Calisanlarim()
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var bugun = DateTime.Today;
        var departmanId = departman.Id;

        var calisanlar = await DepartmanCalisanlari(departmanId)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new CalisanOzetSatiri
            {
                Id = e.Id,
                AdSoyad = e.FirstName + " " + e.LastName,
                Eposta = e.Email,
                AcikGorev = _db.TaskAssignments.Count(a =>
                    a.EmployeeId == e.Id
                    && a.TaskItem!.DepartmentId == departmanId
                    && a.TaskItem.Status != TaskItemStatus.Completed),
                GecikenGorev = _db.TaskAssignments.Count(a =>
                    a.EmployeeId == e.Id
                    && a.TaskItem!.DepartmentId == departmanId
                    && a.TaskItem.Status != TaskItemStatus.Completed
                    && a.TaskItem.Status != TaskItemStatus.AwaitingApproval
                    && a.TaskItem.DueDate != null
                    && a.TaskItem.DueDate < bugun),
                TamamlananGorev = _db.TaskAssignments.Count(a =>
                    a.EmployeeId == e.Id
                    && a.TaskItem!.DepartmentId == departmanId
                    && a.TaskItem.Status == TaskItemStatus.Completed)
            })
            .ToListAsync();

        ViewData["DepartmanAdi"] = departman.Name;
        return View(calisanlar);
    }

    // ---------------- Çalışan ekleme ----------------
    // Yönetici sadece kendi departmanına ve sadece "Çalışan" rolünde personel ekleyebilir.
    // Departman ve rol formdan alınmaz; sunucuda yöneticinin departmanı ve Çalışan rolü olarak atanır.
    // Ad/e-posta/şifre kuralları admin ekranındakiyle aynıdır (PersonelEkleViewModel).

    [HttpGet]
    public async Task<IActionResult> CalisanEkle()
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        ViewData["DepartmanAdi"] = departman.Name;
        return View(new PersonelEkleViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CalisanEkle(PersonelEkleViewModel model)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        // Formdan departman/rol gönderilse bile dikkate alınmaz.
        model.DepartmanId = departman.Id;
        model.RolId = Role.EmployeeId;

        // Girdileri temizle ve yeniden doğrula.
        model.Ad = AdiDuzenle(model.Ad);
        model.Soyad = AdiDuzenle(model.Soyad);
        model.Eposta = (model.Eposta ?? string.Empty).Trim().ToLowerInvariant();
        ModelState.Clear();
        TryValidateModel(model);

        if (ModelState.IsValid && await _db.Employees.AnyAsync(e => e.Email == model.Eposta))
        {
            ModelState.AddModelError(nameof(model.Eposta), EpostaCakismaMesaji);
        }

        if (!ModelState.IsValid)
        {
            return CalisanFormunuGeriDon(model, departman);
        }

        var personel = new Employee
        {
            FirstName = model.Ad,
            LastName = model.Soyad,
            Email = model.Eposta,
            DepartmentId = departman.Id,
            RoleId = Role.EmployeeId,
            IsActive = true
        };
        personel.PasswordHash = _hasher.HashPassword(personel, model.Sifre);

        _db.Employees.Add(personel);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (EpostaBenzersizlikIhlaliMi(ex))
        {
            // Kontrolden sonra, aynı anda başka bir istek aynı e-postayı kaydettiyse.
            _db.Entry(personel).State = EntityState.Detached;
            ModelState.AddModelError(nameof(model.Eposta), EpostaCakismaMesaji);
            return CalisanFormunuGeriDon(model, departman);
        }

        TempData["Basari"] = $"{personel.FirstName} {personel.LastName}, {departman.Name} departmanına çalışan olarak eklendi.";
        return RedirectToAction(nameof(Calisanlarim));
    }

    // Hata durumunda formu geri gösterir; şifre alanları boşaltılır.
    private IActionResult CalisanFormunuGeriDon(PersonelEkleViewModel model, Department departman)
    {
        model.Sifre = string.Empty;
        model.SifreTekrar = string.Empty;
        ViewData["DepartmanAdi"] = departman.Name;
        return View(nameof(CalisanEkle), model);
    }

    // Boşlukları düzenler ve Unicode NFC'ye çevirir (AdminController'daki ile aynı kural).
    private static string AdiDuzenle(string? ad) =>
        Regex.Replace(ad ?? string.Empty, @"\s+", " ").Trim().Normalize(NormalizationForm.FormC);

    // Sadece Employees.Email benzersiz index'inin ihlalini tanır (SQL Server hata 2601/2627).
    private static bool EpostaBenzersizlikIhlaliMi(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 } sql
        && sql.Message.Contains("IX_Employees_Email", StringComparison.OrdinalIgnoreCase);

    // ---------------- Görev listesi (takip) ----------------

    [HttpGet]
    public async Task<IActionResult> Gorevler(TaskItemStatus? durum, int? calisanId, bool geciken = false)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var bugun = DateTime.Today;
        var sorgu = _db.Tasks.Where(t => t.DepartmentId == departman.Id);

        if (durum.HasValue)
        {
            sorgu = sorgu.Where(t => t.Status == durum.Value);
        }

        if (calisanId.HasValue)
        {
            sorgu = sorgu.Where(t => t.Assignments.Any(a => a.EmployeeId == calisanId.Value));
        }

        if (geciken)
        {
            sorgu = sorgu.Where(t =>
                t.Status != TaskItemStatus.Completed && t.Status != TaskItemStatus.AwaitingApproval
                && t.DueDate != null && t.DueDate < bugun);
        }

        var model = new GorevListeViewModel
        {
            DepartmanAdi = departman.Name,
            DurumFiltresi = durum,
            CalisanFiltresi = calisanId,
            SadeceGeciken = geciken,
            Calisanlar = await CalisanSecenekleriAsync(departman.Id),
            Gorevler = await sorgu.VarsayilanSira().SatirlaraDonusturAsync()
        };

        return View(model);
    }

    // ---------------- Görev detayı ----------------

    [HttpGet]
    public async Task<IActionResult> GorevDetay([FromRoute] int id)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var gorev = (await _db.Tasks
            .Where(t => t.Id == id && t.DepartmentId == departman.Id)
            .SatirlaraDonusturAsync())
            .FirstOrDefault();

        if (gorev is null)
        {
            return NotFound();
        }

        return View(gorev);
    }

    // ---------------- Yeni görev ----------------

    [HttpGet]
    public async Task<IActionResult> GorevEkle(int? calisanId)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var model = new GorevFormViewModel { BaslangicTarihi = DateTime.Today };
        if (calisanId.HasValue)
        {
            model.AtananIdler.Add(calisanId.Value);
        }

        await FormuHazirlaAsync(model, departman, Array.Empty<int>());
        return View("GorevForm", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GorevEkle(GorevFormViewModel model)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        model.Id = null;
        model.AtananIdler = model.AtananIdler.Distinct().ToList();

        // Formdan başka departmandan birinin Id'si gönderilse bile kabul edilmez.
        var gecerliIdler = await DepartmanCalisanlari(departman.Id).Select(e => e.Id).ToListAsync();
        if (model.AtananIdler.Any(calisanId => !gecerliIdler.Contains(calisanId)))
        {
            ModelState.AddModelError(nameof(model.AtananIdler),
                "Yalnızca kendi departmanınızdaki aktif çalışanlara görev atayabilirsiniz.");
        }

        if (!ModelState.IsValid)
        {
            await FormuHazirlaAsync(model, departman, Array.Empty<int>());
            return View("GorevForm", model);
        }

        var simdi = DateTime.UtcNow;
        var gorev = new TaskItem
        {
            DepartmentId = departman.Id,
            Title = model.Baslik.Trim(),
            Description = string.IsNullOrWhiteSpace(model.Aciklama) ? null : model.Aciklama.Trim(),
            Priority = model.Oncelik,
            Status = TaskItemStatus.Pending,
            StartDate = model.BaslangicTarihi?.Date,
            DueDate = model.BitisTarihi?.Date,
            CreatedById = MevcutKullaniciId,
            CreatedAt = simdi
        };

        foreach (var calisanId in model.AtananIdler)
        {
            gorev.Assignments.Add(new TaskAssignment
            {
                EmployeeId = calisanId,
                AssignedAt = simdi,
                Note = KisiGorevi(model, calisanId)
            });
        }

        _db.Tasks.Add(gorev);
        await _db.SaveChangesAsync();

        TempData["Basari"] = $"\"{gorev.Title}\" görevi oluşturuldu.";
        return RedirectToAction(nameof(GorevDetay), new { id = gorev.Id });
    }

    // ---------------- Görev düzenleme ----------------

    [HttpGet]
    public async Task<IActionResult> GorevDuzenle([FromRoute] int id)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var gorev = await _db.Tasks
            .AsNoTracking()
            .Include(t => t.Assignments)
            .FirstOrDefaultAsync(t => t.Id == id && t.DepartmentId == departman.Id);

        if (gorev is null)
        {
            return NotFound();
        }

        var mevcutAtananlar = gorev.Assignments.Select(a => a.EmployeeId).ToList();

        var model = new GorevFormViewModel
        {
            Id = gorev.Id,
            Baslik = gorev.Title,
            Aciklama = gorev.Description,
            Oncelik = gorev.Priority,
            Durum = gorev.Status,
            BaslangicTarihi = gorev.StartDate,
            BitisTarihi = gorev.DueDate,
            AtananIdler = mevcutAtananlar,
            KisiGorevleri = gorev.Assignments.ToDictionary(a => a.EmployeeId, a => a.Note)
        };

        await FormuHazirlaAsync(model, departman, mevcutAtananlar);
        return View("GorevForm", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GorevDuzenle([FromRoute] int id, GorevFormViewModel model)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var gorev = await _db.Tasks
            .Include(t => t.Assignments)
            .FirstOrDefaultAsync(t => t.Id == id && t.DepartmentId == departman.Id);

        if (gorev is null)
        {
            return NotFound();
        }

        model.Id = gorev.Id;
        model.AtananIdler = model.AtananIdler.Distinct().ToList();

        var mevcutAtananlar = gorev.Assignments.Select(a => a.EmployeeId).ToList();

        // Departmandaki aktif çalışanlar + göreve zaten atanmış olanlar (sonradan departmandan ayrılmış olsalar bile) seçilebilir.
        var gecerliIdler = await DepartmanCalisanlari(departman.Id).Select(e => e.Id).ToListAsync();
        var izinliIdler = gecerliIdler.Union(mevcutAtananlar).ToHashSet();

        if (model.AtananIdler.Any(calisanId => !izinliIdler.Contains(calisanId)))
        {
            ModelState.AddModelError(nameof(model.AtananIdler),
                "Yalnızca kendi departmanınızdaki aktif çalışanlara görev atayabilirsiniz.");
        }

        if (!Enum.IsDefined(model.Durum))
        {
            ModelState.AddModelError(nameof(model.Durum), "Geçersiz durum.");
        }

        if (!ModelState.IsValid)
        {
            await FormuHazirlaAsync(model, departman, mevcutAtananlar);
            return View("GorevForm", model);
        }

        gorev.Title = model.Baslik.Trim();
        gorev.Description = string.IsNullOrWhiteSpace(model.Aciklama) ? null : model.Aciklama.Trim();
        gorev.Priority = model.Oncelik;
        gorev.StartDate = model.BaslangicTarihi?.Date;
        gorev.DueDate = model.BitisTarihi?.Date;

        // Atamaları eşitle: seçimden çıkarılanlar silinir, kalanların payı güncellenir, yeni seçilenler eklenir.
        foreach (var atama in gorev.Assignments.Where(a => !model.AtananIdler.Contains(a.EmployeeId)).ToList())
        {
            gorev.Assignments.Remove(atama);
            _db.TaskAssignments.Remove(atama);
        }

        foreach (var atama in gorev.Assignments)
        {
            atama.Note = KisiGorevi(model, atama.EmployeeId);
        }

        var simdi = DateTime.UtcNow;
        foreach (var calisanId in model.AtananIdler.Except(mevcutAtananlar))
        {
            gorev.Assignments.Add(new TaskAssignment
            {
                EmployeeId = calisanId,
                AssignedAt = simdi,
                Note = KisiGorevi(model, calisanId)
            });
        }

        if (gorev.Status != model.Durum)
        {
            // Yönetici durumu elle değiştirdi; kişilerin durumu da buna uydurulur.
            gorev.Status = model.Durum;
            gorev.CompletedAt = model.Durum == TaskItemStatus.Completed ? simdi : null;
            KisiDurumlariniAyarla(gorev, model.Durum, simdi);
        }
        else
        {
            // Durum elle değişmediyse, kişi eklenip çıkarılmasına göre yeniden hesaplanır
            // (ör. onay bekleyen göreve yeni kişi eklenirse görev tekrar Devam Ediyor olur).
            GorevSorgulari.DurumuKisilerdenGuncelle(gorev);
        }

        await _db.SaveChangesAsync();

        TempData["Basari"] = $"\"{gorev.Title}\" görevi güncellendi.";
        return RedirectToAction(nameof(GorevDetay), new { id = gorev.Id });
    }

    // ---------------- Onay ----------------
    // Çalışan "tamamladım" dediğinde görev Onay Bekliyor olur. Yönetici onaylarsa Tamamlandı,
    // geri gönderirse tekrar Devam Ediyor olur.

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GorevOnayla([FromRoute] int id, string? donus)
    {
        return await OnayKarariVerAsync(id, onaylandi: true, donus);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GorevGeriGonder([FromRoute] int id, string? donus)
    {
        return await OnayKarariVerAsync(id, onaylandi: false, donus);
    }

    private async Task<IActionResult> OnayKarariVerAsync(int id, bool onaylandi, string? donus)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var gorev = await _db.Tasks
            .Include(t => t.Assignments)
            .FirstOrDefaultAsync(t => t.Id == id && t.DepartmentId == departman.Id);
        if (gorev is null)
        {
            return NotFound();
        }

        if (gorev.Status != TaskItemStatus.AwaitingApproval)
        {
            // Bu arada çalışan onaydan geri çekmiş ya da karar zaten verilmiş olabilir.
            TempData["Hata"] = $"\"{gorev.Title}\" görevi şu an onay beklemiyor (durumu: {GorevEtiketleri.Durum(gorev.Status)}).";
        }
        else if (onaylandi)
        {
            gorev.Status = TaskItemStatus.Completed;
            gorev.CompletedAt = DateTime.UtcNow;
            KisiDurumlariniAyarla(gorev, TaskItemStatus.Completed, gorev.CompletedAt.Value);
            await _db.SaveChangesAsync();
            TempData["Basari"] = $"\"{gorev.Title}\" görevi onaylandı ve tamamlandı.";
        }
        else
        {
            // Herkes geri gönderilir; sadece bir kişiyi geri göndermek için detay sayfasındaki kişi listesi kullanılır.
            gorev.Status = TaskItemStatus.InProgress;
            gorev.CompletedAt = null;
            KisiDurumlariniAyarla(gorev, TaskItemStatus.InProgress, DateTime.UtcNow);
            await _db.SaveChangesAsync();
            TempData["Basari"] = $"\"{gorev.Title}\" görevi çalışanlara geri gönderildi (Devam Ediyor).";
        }

        // Liste sayfasından gelindiyse oraya, değilse detay sayfasına dönülür.
        return donus == "liste"
            ? RedirectToAction(nameof(Gorevler), new { durum = TaskItemStatus.AwaitingApproval })
            : RedirectToAction(nameof(GorevDetay), new { id = gorev.Id });
    }

    // Sadece bir kişinin payını geri gönderir (ör. bir kişinin işi eksikse). Görev Devam Ediyor olur.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> KisiyiGeriGonder([FromRoute] int id, int calisanId)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var gorev = await _db.Tasks
            .Include(t => t.Assignments).ThenInclude(a => a.Employee)
            .FirstOrDefaultAsync(t => t.Id == id && t.DepartmentId == departman.Id);
        if (gorev is null)
        {
            return NotFound();
        }

        var atama = gorev.Assignments.FirstOrDefault(a => a.EmployeeId == calisanId);
        if (atama is null)
        {
            return NotFound();
        }

        if (gorev.Status == TaskItemStatus.Completed)
        {
            TempData["Hata"] = "Onaylanmış görevde geri gönderme yapılamaz. Önce görevi düzenleyip durumunu değiştirin.";
        }
        else if (atama.Status != TaskItemStatus.Completed)
        {
            TempData["Hata"] = $"{atama.Employee?.FullName} payını henüz bitirmemiş; geri gönderilecek bir şey yok.";
        }
        else
        {
            atama.Status = TaskItemStatus.InProgress;
            atama.CompletedAt = null;
            GorevSorgulari.DurumuKisilerdenGuncelle(gorev);
            await _db.SaveChangesAsync();
            TempData["Basari"] = $"{atama.Employee?.FullName} kişisinin payı geri gönderildi (Çalışıyor).";
        }

        return RedirectToAction(nameof(GorevDetay), new { id = gorev.Id });
    }

    // Formdaki kişiye özel görev metni (boşsa null).
    private static string? KisiGorevi(GorevFormViewModel model, int calisanId) =>
        model.KisiGorevleri.TryGetValue(calisanId, out var metin) && !string.IsNullOrWhiteSpace(metin)
            ? metin.Trim()
            : null;

    // Görevin durumu yönetici tarafından belirlendiğinde kişilerin durumunu uygun hale getirir.
    //   Tamamlandı / Onay Bekliyor -> herkes "Bitirdi"
    //   Devam Ediyor               -> bitirmiş olanlar tekrar "Çalışıyor"
    //   Bekliyor                   -> herkes "Başlamadı"
    private static void KisiDurumlariniAyarla(TaskItem gorev, TaskItemStatus gorevDurumu, DateTime zaman)
    {
        foreach (var atama in gorev.Assignments)
        {
            switch (gorevDurumu)
            {
                case TaskItemStatus.Completed:
                case TaskItemStatus.AwaitingApproval:
                    if (atama.Status != TaskItemStatus.Completed)
                    {
                        atama.Status = TaskItemStatus.Completed;
                        atama.CompletedAt = zaman;
                    }
                    break;

                case TaskItemStatus.InProgress:
                    if (atama.Status == TaskItemStatus.Completed)
                    {
                        atama.Status = TaskItemStatus.InProgress;
                        atama.CompletedAt = null;
                    }
                    break;

                default:
                    atama.Status = TaskItemStatus.Pending;
                    atama.CompletedAt = null;
                    break;
            }
        }
    }

    // ---------------- Görev silme ----------------

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GorevSil([FromRoute] int id)
    {
        var departman = await DepartmanimAsync();
        if (departman is null)
        {
            return View("DepartmanYok");
        }

        var gorev = await _db.Tasks.FirstOrDefaultAsync(t => t.Id == id && t.DepartmentId == departman.Id);
        if (gorev is null)
        {
            return NotFound();
        }

        // Atamalar ilişki ayarı (Cascade) sayesinde görevle birlikte silinir.
        _db.Tasks.Remove(gorev);
        await _db.SaveChangesAsync();

        TempData["Basari"] = $"\"{gorev.Title}\" görevi silindi.";
        return RedirectToAction(nameof(Gorevler));
    }

    // ---------------- Yardımcılar ----------------

    // Giriş yapan yöneticinin yönettiği departman. Atanmamışsa null.
    private async Task<Department?> DepartmanimAsync()
    {
        var yoneticiId = MevcutKullaniciId;
        return await _db.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.ManagerId == yoneticiId);
    }

    // Departmandaki aktif "Çalışan" rolündeki kişiler (yöneticinin kendisi dahil değil).
    private IQueryable<Employee> DepartmanCalisanlari(int departmanId) =>
        _db.Employees
            .AsNoTracking()
            .Where(e => e.DepartmentId == departmanId && e.IsActive && e.RoleId == Role.EmployeeId);

    private Task<List<CalisanSecenegi>> CalisanSecenekleriAsync(int departmanId) =>
        DepartmanCalisanlari(departmanId)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new CalisanSecenegi
            {
                Id = e.Id,
                AdSoyad = e.FirstName + " " + e.LastName,
                Eposta = e.Email
            })
            .ToListAsync();

    // Formun gösterilmesi için departman adını ve seçilebilir çalışanları doldurur.
    // Göreve önceden atanmış ama artık departmanda olmayan kişiler de "departman dışı" olarak listeye eklenir.
    private async Task FormuHazirlaAsync(GorevFormViewModel model, Department departman, IReadOnlyCollection<int> mevcutAtananlar)
    {
        model.DepartmanAdi = departman.Name;
        model.Calisanlar = await CalisanSecenekleriAsync(departman.Id);

        var listedeOlmayanlar = mevcutAtananlar
            .Where(atananId => model.Calisanlar.All(c => c.Id != atananId))
            .ToList();

        if (listedeOlmayanlar.Count > 0)
        {
            var disaridakiler = await _db.Employees
                .AsNoTracking()
                .Where(e => listedeOlmayanlar.Contains(e.Id))
                .Select(e => new CalisanSecenegi
                {
                    Id = e.Id,
                    AdSoyad = e.FirstName + " " + e.LastName,
                    Eposta = e.Email,
                    DepartmanDisi = true
                })
                .ToListAsync();

            model.Calisanlar.AddRange(disaridakiler);
        }
    }
}
