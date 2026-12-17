// Copyright (c) 2026 PanZuSama
// Original project: https://github.com/PanZuSama/QuizEngine
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows.Media.Imaging;
using QRCoder;

namespace QuizEngine.Helpers
{
    public static class QrCodeHelper
    {
        public static BitmapImage? GenerateQrBitmap(string? payload, int pixelsPerModule = 8)
        {
            if (string.IsNullOrWhiteSpace(payload)) return null;

            try
            {
                using var generator = new QRCodeGenerator();
                using var data = generator.CreateQrCode(payload.Trim(), QRCodeGenerator.ECCLevel.M);
                using var png = new PngByteQRCode(data);
                byte[] bytes = png.GetGraphic(
                    pixelsPerModule,
                    new byte[] { 15, 23, 42, 255 },   // Deep Obsidian modules
                    new byte[] { 248, 250, 252, 255 }, // Crisp light quiet zone for fast camera scanning
                    drawQuietZones: true);

                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(bytes))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                }
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }
    }
}
