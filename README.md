# TaskFlow

TaskFlow, projelerinizi ve görevlerinizi tek yerden yönetmenizi sağlayan bir **Windows masaüstü uygulamasıdır**.
Kanban panosu, takvim, istatistik ekranı ve yapay zekâ destekli görev önerisi altyapısı içerir.
Veriler yerel bir SQLite veritabanında saklanır; sunucu veya hesap gerektirmez.

> **Durum:** Aktif geliştirme aşamasında. Hazır ve planlanan özellikler aşağıda listelenmiştir.

---

## İçindekiler

- [Özellikler](#özellikler)
- [Teknolojiler](#teknolojiler)
- [Mimari](#mimari)
- [Gereksinimler](#gereksinimler)
- [Kurulum ve Çalıştırma](#kurulum-ve-çalıştırma)
- [Yapılandırma](#yapılandırma)
- [Veritabanı](#veritabanı)
- [Yapay Zekâ (Gemini) Entegrasyonu](#yapay-zekâ-gemini-entegrasyonu)
- [Testler](#testler)
- [Güvenlik](#güvenlik)
- [Lisans](#lisans)

---

## Özellikler

### Masaüstü uygulamasında hazır olanlar

| Ekran | Açıklama |
|---|---|
| **Giriş / Kayıt** | E-posta ve parola ile yerel hesap. Parola göster/gizle, anlık parola kuralı ipuçları. |
| **Genel Bakış** | Proje ve görev sayıları, geciken ve 24 saat içinde teslimi yaklaşan görevler, genel ve proje bazında tamamlanma oranları, 7 gün içindeki görevler, okunmamış bildirim sayısı. |
| **Projeler** | Proje oluşturma, düzenleme ve silme. |
| **Kanban Panosu** | Yapılacak / Devam Ediyor / Tamamlandı sütunları; sürükle-bırak ile taşıma ve sıralama. |
| **Görevler** | Görev listesi; başlık, açıklama, öncelik ve teslim tarihi düzenleme. |
| **Takvim** | Teslim tarihi olan görevlerin aylık takvim görünümü. |

### Altyapısı hazır, arayüzü planlanan özellikler

- **Bildirimler:** Görev durumu değişikliği bildirimleri ve okundu/okunmadı yönetimi.
- **Teslim tarihi hatırlatıcıları:** Geciken ve yaklaşan görevler için tekrarlanmayan hatırlatıcılar.
- **AI Asistanı:** Bir proje ve hedef için Türkçe, uygulanabilir görev önerileri (Google Gemini).

---

## Teknolojiler

- **.NET 10** (C#), SDK sürümü `global.json` ile sabitlenmiştir
- **Windows Forms** + **DevExpress WinForms 26.2** (WXI teması)
- **Entity Framework Core 10** + **SQLite**
- **Microsoft.Extensions.DependencyInjection**
- **ASP.NET Core Identity parola hashleme** (`PasswordHasher`, PBKDF2)
- **Google Gemini Interactions API** (`HttpClient` + `System.Text.Json`)
- **xUnit** (birim ve entegrasyon testleri)

---

## Mimari

Katmanlı (Clean Architecture benzeri) bir yapı kullanılır. Bağımlılıklar içe doğrudur. Windows ve DevExpress
bağımlılığı yalnızca `TaskFlow.Desktop` projesindedir; diğer katmanlar platformdan bağımsızdır.

```
TaskFlow.Desktop ──► TaskFlow.Infrastructure ──► TaskFlow.Application ──► TaskFlow.Domain
        └──────────────────────────────────────────►┘
```

```
TaskFlow/
├── src/
│   ├── TaskFlow.Domain/          Entity'ler (UserAccount, Project, WorkItem, Notification), iş kuralları
│   ├── TaskFlow.Application/     Servisler, DTO'lar, repository ve sağlayıcı arayüzleri
│   ├── TaskFlow.Infrastructure/  EF Core, SQLite, migration'lar, parola hashleme, Gemini sağlayıcısı, DI kayıtları
│   └── TaskFlow.Desktop/         Windows Forms + DevExpress arayüzü
├── tests/
│   ├── TaskFlow.Domain.Tests/          Domain birim testleri
│   └── TaskFlow.Infrastructure.Tests/  Servis, repository ve veritabanı entegrasyon testleri
└── tools/
    └── TaskFlow.AiSmokeTest/     Gerçek Gemini bağlantısını elle doğrulama aracı
```

Temel tasarım kararları:

- **Sahiplik kontrolü:** Her sorgu kullanıcı kimliğiyle filtrelenir. Başka bir kullanıcıya ait kayıt, hiç yokmuş gibi (`NotFound`) davranır.
- **İşlem başına scope:** Arayüzdeki her servis çağrısı kendi DI scope'unda ve kendi `DbContext`'iyle çalışır (`ScopedOperationRunner`).
- **Sonuç nesneleri:** Beklenen hatalar (geçersiz girdi, bulunamadı vb.) istisna yerine `ServiceResult` ile döner. Beklenmeyen hatalar gizlenmez.
- **Deterministik zaman:** Zamana bağlı hesaplar `TimeProvider` kullanır ve testlerde sabitlenebilir.

---

## Gereksinimler

| Amaç | Gereksinim |
|---|---|
| Uygulamayı çalıştırmak | Windows 10/11 |
| Derlemek ve testleri çalıştırmak | Windows, macOS veya Linux üzerinde [.NET SDK 10.0.405](https://dotnet.microsoft.com/download) veya daha yeni 10.0.x sürümü |
| Desktop projesini derlemek | Geçerli bir **DevExpress lisansı** (deneme sürümü dahil) |

Desktop projesi `EnableWindowsTargeting` ayarıyla macOS ve Linux'ta da **derlenebilir**, ancak yalnızca Windows'ta **çalışır**.

### DevExpress lisansı

DevExpress paketleri NuGet.org'dan indirilir, ancak derleme için lisans anahtarı gerekir.
[DevExpress hesabınızdan](https://www.devexpress.com/) aldığınız `DevExpress_License.txt` dosyasını varsayılan konuma koyun:

- **Windows:** `%AppData%\DevExpress\DevExpress_License.txt`
- **macOS:** `~/Library/Application Support/DevExpress/DevExpress_License.txt`

Lisans dosyası `.gitignore` ile hariç tutulmuştur; **asla repoya eklemeyin**. Deneme lisansıyla derlemede
`DX1000` uyarısı görülmesi normaldir.

---

## Kurulum ve Çalıştırma

```bash
# 1. Depoyu klonlayın
git clone https://github.com/zilan-fidan/TaskFlow.git
cd TaskFlow

# 2. Yerel araçları (dotnet-ef) geri yükleyin
dotnet tool restore

# 3. Derleyin
dotnet build TaskFlow.sln

# 4. Uygulamayı başlatın (yalnızca Windows)
dotnet run --project src/TaskFlow.Desktop
```

İlk açılışta veritabanı otomatik olarak oluşturulur ve migration'lar uygulanır. Ardından giriş ekranından
**Kayıt Ol** ile bir hesap oluşturup giriş yapabilirsiniz.

---

## Yapılandırma

Tüm ayarlar ortam değişkenleriyle yapılır; hiçbiri zorunlu değildir.

| Değişken | Açıklama | Varsayılan |
|---|---|---|
| `TASKFLOW_DB_PATH` | SQLite veritabanı dosyasının tam yolu | Aşağıdaki [varsayılan konum](#veritabanı) |
| `GEMINI_API_KEY` | Google Gemini API anahtarı. Tanımlı değilse AI özellikleri devre dışı kalır, diğer her şey çalışır. | — |
| `TASKFLOW_GEMINI_MODEL` | Kullanılacak Gemini modeli | `gemini-3.5-flash-lite` |

Örnek (PowerShell):

```powershell
$env:GEMINI_API_KEY = "<anahtarınız>"
dotnet run --project src/TaskFlow.Desktop
```

Örnek (macOS / Linux):

```bash
export TASKFLOW_DB_PATH="$HOME/taskflow-dev.db"
```

---

## Veritabanı

Varsayılan veritabanı konumu:

- **Windows:** `%LOCALAPPDATA%\TaskFlow\taskflow.db`
- **macOS:** `~/Library/Application Support/TaskFlow/taskflow.db`

`TASKFLOW_DB_PATH` tanımlıysa onun gösterdiği dosya kullanılır. Veritabanı dosyaları (`*.db`, `*.db-wal`, `*.db-shm`)
`.gitignore` ile hariç tutulmuştur.

Uygulama açılışta bekleyen migration'ları otomatik uygular. Dosya kilitliyse, bozuksa veya erişim izni yoksa
anlaşılır bir hata mesajı gösterilir.

### Migration komutları

```bash
# Yeni migration oluşturma
dotnet ef migrations add <MigrationAdi> --project src/TaskFlow.Infrastructure --output-dir Persistence/Migrations

# Migration'ları elle uygulama (TASKFLOW_DB_PATH dikkate alınır)
dotnet ef database update --project src/TaskFlow.Infrastructure
```

---

## Yapay Zekâ (Gemini) Entegrasyonu

`GeminiTaskSuggestionProvider`, [Gemini Interactions API](https://ai.google.dev/) ile çalışır:

- API anahtarı yalnızca `x-goog-api-key` header'ında gönderilir.
- `store: false` ile durumsuz istek yapılır.
- Yanıt bir JSON şemasıyla yapılandırılmış olarak istenir.
- Sağlayıcıya **yalnızca** proje adı, proje açıklaması, kullanıcının hedefi ve istenen öneri sayısı (1–5) gönderilir. Kullanıcı bilgisi, veritabanı kimliği veya diğer projelerin verileri gönderilmez.
- Yapay zekâ yanıtı güvenilir kabul edilmez; her öneri Domain kurallarına göre doğrulanır. Öneriler otomatik olarak kaydedilmez.
- Ağ hatası, zaman aşımı, kota aşımı ve geçersiz yanıt durumları anlaşılır Türkçe mesajlara dönüştürülür.

### Bağlantıyı elle test etme

Otomatik testler gerçek API'yi çağırmaz. Gerçek bağlantıyı doğrulamak için smoke test aracını kullanın.
Araç, kişisel bilgi içermeyen örnek bir projeyle üç öneri ister ve veritabanına dokunmaz:

```bash
export GEMINI_API_KEY="<anahtarınız>"
dotnet run --project tools/TaskFlow.AiSmokeTest
```

---

## Testler

```bash
dotnet test TaskFlow.sln
```

- **TaskFlow.Domain.Tests:** Entity kuralları ve doğrulamalar.
- **TaskFlow.Infrastructure.Tests:** Servisler, repository'ler, migration'lar, DI kayıtları ve Gemini sağlayıcısı.
  - Bellek içi veya geçici SQLite veritabanları kullanılır; **gerçek kullanıcı veritabanına dokunulmaz**.
  - HTTP çağrıları sahte `HttpMessageHandler` ile yapılır; **gerçek API çağrısı yapılmaz**.

Testler platformdan bağımsızdır; Windows, macOS ve Linux'ta çalışır.

---

## Güvenlik

- Parolalar düz metin olarak saklanmaz. ASP.NET Core Identity `PasswordHasher` (PBKDF2, 220.000 iterasyon) kullanılır.
- Parola kuralı: 15–128 karakter. Karakter türü zorunluluğu yoktur; uzun ve hatırlanabilir parolalar önerilir.
- Parolalar, parola hash'leri ve API anahtarları loglanmaz, hata mesajlarında veya DTO'larda yer almaz.
- Oturum bilgisi (kullanıcı kimliği, ad, e-posta) yalnızca bellekte tutulur ve çıkışta temizlenir.
- Gizli bilgiler (API anahtarı, DevExpress lisansı, `.env` dosyaları, veritabanı) repoya eklenmez.

---

## Lisans

Bu depo için henüz bir lisans belirlenmemiştir.

DevExpress bileşenleri ticari lisansa tabidir. Projeyi derlemek ve dağıtmak için geçerli bir
[DevExpress lisansı](https://www.devexpress.com/buy/) gerekir.
