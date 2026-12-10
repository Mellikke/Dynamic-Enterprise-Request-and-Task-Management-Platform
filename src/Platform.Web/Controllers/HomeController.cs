using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Platform.Web.Data;
using Platform.Web.Models;

namespace Platform.Web.Controllers;

public class HomeController : Controller
{
    // Hangi bilginin yanlış olduğu söylenmez (e-posta var mı yok mu tahmin edilemesin).
    private const string HataliGirisMesaji = "E-posta veya şifre hatalı.";

    // _Layout.cshtml ile ortak kullanılan adlar.
    public const string BeniUnutmaClaim = "BeniUnutma";
    public const string YeniGirisAnahtari = "YeniGiris";

    private readonly AppDbContext _db;
    private readonly IPasswordHasher<Employee> _hasher;

    public HomeController(AppDbContext db, IPasswordHasher<Employee> hasher)
    {
        _db = db;
        _hasher = hasher;
    }

    public IActionResult Index()
    {
        // "Beni unutma" ile oturumu açık kalan kullanıcı tekrar giriş yapmadan kendi paneline gider.
        if (User.IsInRole(AdminRolu))
        {
            return RedirectToAction("adminDashboard", "Admin");
        }

        if (User.IsInRole(YoneticiRolu))
        {
            return RedirectToAction("Index", "Yonetici");
        }

        if (User.IsInRole(CalisanRolu))
        {
            return RedirectToAction("Index", "Calisan");
        }

        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }
    // Cookie'deki rol bilgileri. AdminController User.IsInRole("Admin") ile kontrol eder.
    private const string AdminRolu = "Admin";
    private const string YoneticiRolu = "Yonetici";
    private const string CalisanRolu = "Calisan";

    // ---------------- Kullanıcı (Çalışan) girişi ----------------

    [HttpGet]
    public IActionResult kullaniciGiris()
    {
        if (User.IsInRole(CalisanRolu))
        {
            return RedirectToAction("Index", "Calisan");
        }

        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> kullaniciGiris(string? Email, string? Password, bool RememberMe = false)
    {
        return RolIleGirisYapAsync(Email, Password, RememberMe,
            Role.EmployeeId, CalisanRolu, nameof(kullaniciGiris), "Index", "Calisan");
    }

    [HttpGet]
    [Authorize(Roles = CalisanRolu)]
    public IActionResult kullaniciPanel()
    {
        // Panel artık CalisanController'da; eski adres yeni sayfaya yönlenir.
        return RedirectToAction("Index", "Calisan");
    }

    // ---------------- Yönetici girişi ----------------

    [HttpGet]
    public IActionResult yoneticiGiris()
    {
        if (User.IsInRole(YoneticiRolu))
        {
            return RedirectToAction("Index", "Yonetici");
        }

        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> yoneticiGiris(string? Email, string? Password, bool RememberMe = false)
    {
        return RolIleGirisYapAsync(Email, Password, RememberMe,
            Role.ManagerId, YoneticiRolu, nameof(yoneticiGiris), "Index", "Yonetici");
    }

    [HttpGet]
    [Authorize(Roles = YoneticiRolu)]
    public IActionResult yoneticiPanel()
    {
        // Panel artık YoneticiController'da; eski adres yeni sayfaya yönlenir.
        return RedirectToAction("Index", "Yonetici");
    }

    // ---------------- Admin girişi ----------------

    [HttpGet]
    public IActionResult adminGiris()
    {
        // Zaten admin olarak giriş yapılmışsa formu tekrar göstermeye gerek yok.
        if (User.IsInRole(AdminRolu))
        {
            return RedirectToAction("adminDashboard", "Admin");
        }

        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> adminGiris(string? Email, string? Password, bool RememberMe = false)
    {
        return RolIleGirisYapAsync(Email, Password, RememberMe,
            Role.AdminId, AdminRolu, nameof(adminGiris), "adminDashboard", "Admin");
    }

    // ---------------- Çıkış ----------------

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cikis()
    {
        // TempData'daki "yeni giriş" notu kalmışsa temizlenir.
        TempData.Remove(YeniGirisAnahtari);
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Index));
    }

    // ---------------- Ortak giriş mantığı ----------------

    // Üç giriş sayfası da bunu kullanır. Kişi sadece kendi rolünün sayfasından girebilir
    // (ör. yönetici hesabıyla kullanıcı girişinden girilemez).
    private async Task<IActionResult> RolIleGirisYapAsync(
        string? email, string? sifre, bool beniUnutma,
        int beklenenRolId, string rolAdi, string girisSayfasi,
        string hedefAction, string hedefController)
    {
        // Personel eklerken e-posta küçük harfe çevrilip kaydediliyor; burada da aynısı yapılır.
        var eposta = (email ?? string.Empty).Trim().ToLowerInvariant();

        if (eposta.Length == 0 || string.IsNullOrEmpty(sifre))
        {
            return GirisHatasi(girisSayfasi, "E-posta ve şifre boş bırakılamaz.", eposta);
        }

        var personel = await _db.Employees.FirstOrDefaultAsync(e => e.Email == eposta);

        // Kayıt yoksa, rolü bu sayfaya uygun değilse, pasifse veya şifre yanlışsa aynı mesaj gösterilir.
        if (personel is null
            || personel.RoleId != beklenenRolId
            || !personel.IsActive
            || !SifreDogrula(personel, sifre, out var yenidenHashlenmeli))
        {
            return GirisHatasi(girisSayfasi, HataliGirisMesaji, eposta);
        }

        // Şifre düz metin ya da eski ayarla hash'lenmişse güncel hash ile kaydedilir.
        if (yenidenHashlenmeli)
        {
            personel.PasswordHash = _hasher.HashPassword(personel, sifre);
            await _db.SaveChangesAsync();
        }

        var kimlikBilgileri = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, personel.Id.ToString()),
            new(ClaimTypes.Name, personel.FullName),
            new(ClaimTypes.Email, personel.Email),
            new(ClaimTypes.Role, rolAdi),
            // Sayfa düzeni (_Layout) bu bilgiye bakarak "Beni unutma" seçilmediyse sekme kapanınca oturumu kapatır.
            new(BeniUnutmaClaim, beniUnutma ? "1" : "0")
        };

        var kimlik = new ClaimsIdentity(kimlikBilgileri, CookieAuthenticationDefaults.AuthenticationScheme);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(kimlik),
            new AuthenticationProperties { IsPersistent = beniUnutma }); // "Beni unutma" işaretliyse tarayıcı kapansa da oturum kalır.

        // Girişten sonraki ilk sayfa, bu sekmede oturumun açıldığını tarayıcıya (sessionStorage) not eder.
        TempData[YeniGirisAnahtari] = true;

        return RedirectToAction(hedefAction, hedefController);
    }

    // Formu hata mesajıyla tekrar gösterir. Şifre geri gönderilmez, e-posta korunur.
    private IActionResult GirisHatasi(string girisSayfasi, string mesaj, string eposta)
    {
        ViewBag.Hata = mesaj;
        ViewBag.Eposta = eposta;
        return View(girisSayfasi);
    }

    // Şifreyi doğrular. Veritabanına elle düz metin şifre yazılmışsa (hash değilse) onu da kabul eder
    // ve yenidenHashlenmeli = true döner; böylece ilk başarılı girişte şifre hash'lenip kaydedilir.
    private bool SifreDogrula(Employee personel, string sifre, out bool yenidenHashlenmeli)
    {
        yenidenHashlenmeli = false;
        var kayitliDeger = personel.PasswordHash;

        if (string.IsNullOrEmpty(kayitliDeger))
        {
            return false;
        }

        if (HashGibiGorunuyor(kayitliDeger))
        {
            var sonuc = _hasher.VerifyHashedPassword(personel, kayitliDeger, sifre);
            yenidenHashlenmeli = sonuc == PasswordVerificationResult.SuccessRehashNeeded;
            return sonuc != PasswordVerificationResult.Failed;
        }

        // Düz metin karşılaştırma — sabit sürede yapılır (zamanlama saldırısına karşı).
        var eslesti = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(kayitliDeger),
            Encoding.UTF8.GetBytes(sifre));

        yenidenHashlenmeli = eslesti;
        return eslesti;
    }

    // PasswordHasher'ın ürettiği hash'ler Base64'tür ve çözülünce en az 49 bayt olur,
    // ilk baytı da sürüm işaretidir (0x00 = V2, 0x01 = V3). Buna uymayan değer düz metin sayılır.
    private static bool HashGibiGorunuyor(string deger)
    {
        var tampon = new byte[deger.Length];
        if (!Convert.TryFromBase64String(deger, tampon, out var uzunluk))
        {
            return false;
        }

        return uzunluk >= 49 && (tampon[0] == 0x00 || tampon[0] == 0x01);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
