using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading.Tasks;

internal static class TesseractOcr
{
    internal static string FindExecutable(string configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string path = Path.GetFullPath(configuredPath);
            if (!string.Equals(Path.GetFileName(path), "tesseract.exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new FileNotFoundException("По указанному пути не найден tesseract.exe.");
            return path;
        }

        foreach (string root in new[] { AppDomain.CurrentDomain.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
        {
            if (string.IsNullOrEmpty(root)) continue;
            string path = Path.Combine(root, "Tesseract-OCR", "tesseract.exe");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Установите Tesseract OCR или поместите его в папку Tesseract-OCR рядом с ClipToolset.exe.");
    }

    internal static string DescribeInstallation(string configuredPath)
    {
        try
        {
            string executable = FindExecutable(configuredPath);
            bool english = HasModel(executable, "eng");
            bool russian = HasModel(executable, "rus");
            if (english && russian) return "Доступны режимы English и Рус + Eng.";
            if (english) return "Доступен English. Для Рус + Eng добавьте rus.traineddata.";
            return "Для распознавания добавьте eng.traineddata в папку tessdata.";
        }
        catch (FileNotFoundException)
        {
            return string.IsNullOrWhiteSpace(configuredPath)
                ? "Автопоиск: Tesseract не найден." : "По указанному пути не найден tesseract.exe.";
        }
        catch (ArgumentException) { return "Проверьте путь к tesseract.exe."; }
        catch (NotSupportedException) { return "Проверьте путь к tesseract.exe."; }
        catch (IOException) { return "Не удалось проверить путь к tesseract.exe."; }
    }

    static bool HasModel(string executable, string name)
    {
        return File.Exists(Path.Combine(Path.GetDirectoryName(executable), "tessdata", name + ".traineddata"));
    }

    internal static async Task<string> Read(Bitmap source, string executable, bool mixed)
    {
        string directory = Path.GetDirectoryName(executable);

        foreach (string model in mixed ? new[] { "eng", "rus" } : new[] { "eng" })
            if (!HasModel(executable, model))
                throw new FileNotFoundException("В папке tessdata отсутствует языковая модель " + model + ".traineddata.");

        const int border = 8;
        int scale = Math.Max(source.Width, source.Height) <= 1400 ? 2 : 1;
        using (var buffer = new MemoryStream())
        {
            int width = source.Width * scale, height = source.Height * scale;
            using (var image = new Bitmap(width + border * 2, height + border * 2, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(image))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source, border, border, width, height);
                }
                image.Save(buffer, ImageFormat.Png);
            }

            var info = new ProcessStartInfo {
                FileName = executable, WorkingDirectory = directory,
                Arguments = "stdin stdout --psm 6 --tessdata-dir tessdata -l " + (mixed ? "rus+eng" : "eng"),
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(info))
            {
                var job = Exchange(process, buffer);
                if (await Task.WhenAny(job, Task.Delay(25000)) != job)
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { }
                    try { await job; }
                    catch (IOException) { }
                    throw new TimeoutException("Tesseract не успел завершить распознавание. Выделите меньшую область.");
                }
                return await job;
            }
        }
    }

    static async Task<string> Exchange(Process process, MemoryStream buffer)
    {
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        buffer.Position = 0;
        try { await buffer.CopyToAsync(process.StandardInput.BaseStream); }
        catch (IOException) { /* The process can reject its input before the pipe is written. */ }
        finally { process.StandardInput.Close(); }
        await Task.WhenAll(output, errors);
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException("Tesseract не смог распознать область. " + (await errors).Trim());
        return (await output).Trim().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
    }
}
