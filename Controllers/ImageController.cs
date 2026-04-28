using Microsoft.AspNetCore.Mvc;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using JewelryComposer.Services;

namespace JewelryComposer.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ImageController : ControllerBase
{
    private readonly ImageProcessingService _imageService;

    public ImageController(ImageProcessingService imageService)
    {
        _imageService = imageService;
    }

    [HttpPost("compose")]
    [RequestSizeLimit(100_000_000)]
    public async Task<IActionResult> Compose(
        IFormFile? kolye,
        IFormFile? yuzuk,
        IFormFile? kupe,
        IFormFile? bileklik)
    {
        try
        {
            var kolyeImg    = kolye    != null ? await _imageService.WhitenBackgroundAsync(kolye.OpenReadStream())    : null;
            var yuzukImg    = yuzuk    != null ? await _imageService.WhitenBackgroundAsync(yuzuk.OpenReadStream())    : null;
            var kupeImg     = kupe     != null ? await _imageService.WhitenBackgroundAsync(kupe.OpenReadStream())     : null;
            var bileklikImg = bileklik != null ? await _imageService.WhitenBackgroundAsync(bileklik.OpenReadStream()) : null;

            var result = _imageService.CreateComposite(kolyeImg, yuzukImg, kupeImg, bileklikImg);

            kolyeImg?.Dispose();
            yuzukImg?.Dispose();
            kupeImg?.Dispose();
            bileklikImg?.Dispose();

            return File(result, "image/jpeg", "kompozit.jpg");
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("preview")]
    [RequestSizeLimit(100_000_000)]
    public async Task<IActionResult> Preview(IFormFile file)
    {
        try
        {
            using var processed = await _imageService.WhitenBackgroundAsync(file.OpenReadStream());
            using var ms = new MemoryStream();
            processed.SaveAsJpeg(ms, new JpegEncoder { Quality = 97 });
            return File(ms.ToArray(), "image/jpeg");
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}
