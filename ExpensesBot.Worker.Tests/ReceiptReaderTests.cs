using ExpensesBot.Data;
using ExpensesBot.Data.Entities;
using ExpensesBot.Worker;
using FluentAssertions;
using SkiaSharp;
using ZXing;
using ZXing.QrCode;

namespace ExpensesBot.Worker.Tests;

/// <summary>Receipts read off a photo: the fiscal QR first, the model's answer otherwise.</summary>
public class ReceiptReaderTests
{
    /// <summary>A PNG with a QR code of <paramref name="text"/>, as a phone would photograph it (with a margin).</summary>
    public static byte[] QrPng(string text)
    {
        var matrix = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 400, 400);
        using var bitmap = new SKBitmap(matrix.Width, matrix.Height);
        for (var y = 0; y < matrix.Height; y++)
            for (var x = 0; x < matrix.Width; x++)
                bitmap.SetPixel(x, y, matrix[x, y] ? SKColors.Black : SKColors.White);

        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    [Fact]
    public void TheQr_IsFoundOnThePhoto() =>
        ReceiptImageReader.DecodeQr(QrPng("t=20261128T1830&s=1234.50&fn=1&i=2&fp=3&n=1")).Should().Be("t=20261128T1830&s=1234.50&fn=1&i=2&fp=3&n=1");

    [Fact]
    public void NotAnImage_IsNoQr() => ReceiptImageReader.DecodeQr([1, 2, 3]).Should().BeNull();

    [Theory]
    [InlineData("""{"total": 12500, "currency": "AMD", "merchant": "SAS", "date": "2026-11-28", "time": "18:05", "refund": false}""", 1250000, "AMD", "SAS")]
    [InlineData("```json\n{\"total\": 99.9, \"currency\": null, \"merchant\": null, \"date\": null}\n```", 9990, null, null)]
    public void TheModelsAnswer_IsRead(string answer, long minor, string? currency, string? merchant)
    {
        var receipt = ReceiptImageReader.ParseModelAnswer(answer)!;
        (receipt.AmountMinor, receipt.Currency, receipt.Merchant).Should().Be((minor, currency, merchant));
    }

    [Theory]
    [InlineData("""{"total": null}""")]
    [InlineData("""{"total": -5}""")]
    [InlineData("I can't read it")]
    public void NoTotal_IsNoReceipt(string answer) => ReceiptImageReader.ParseModelAnswer(answer).Should().BeNull();
}
