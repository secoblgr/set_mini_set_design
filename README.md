# Jewelry Composer

Kolye, yüzük, küpe ve bileklik görsellerini arkaplanı beyazlaştırarak tek bir kompozit karede birleştiren .NET 8 Web API uygulaması.

## Kurulum

### Gereksinimler
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8)

### Çalıştırma

```bash
cd JewelryComposer
dotnet restore
dotnet run
```

Tarayıcıda aç: http://localhost:5000

## Kullanım

1. Her kategori için görsel yükle (Kolye, Yüzük, Küpe, Bileklik)
2. "Kompozit Oluştur" butonuna tıkla
3. Sonuç görselini indir

## API Endpoint'leri

### POST /api/image/compose
Form alanları: `kolye`, `yuzuk`, `kupe`, `bileklik` (hepsi opsiyonel)  
Döner: JPEG kompozit görsel

### POST /api/image/preview
Form alanı: `file`  
Döner: Arkaplanı temizlenmiş JPEG görsel

## Proje Yapısı

```
JewelryComposer/
├── Program.cs                          # Uygulama başlangıcı
├── JewelryComposer.csproj              # Proje dosyası
├── Controllers/
│   └── ImageController.cs             # API endpoint'leri
├── Services/
│   └── ImageProcessingService.cs      # Arkaplan temizleme + kompozit oluşturma
└── wwwroot/
    └── index.html                     # Bootstrap arayüzü
```
