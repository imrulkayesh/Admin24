// Services/HomeDocumentStore.cs
// Files of the home dashboard documents (Admin Rules / Holiday / Dress Code).
// appsettings.json (optional):  "Home": { "DocumentFolder": "D:\\Admin247\\Documents" }
// Not set -> <content root>/App_Data/Uploads/Documents (created automatically, not a public web folder).
// Only PDF / Word: the extension AND the first bytes must match (a renamed file is refused). Max 20 MB. Never overwrites.
using Microsoft.AspNetCore.Hosting;

namespace AlphaCare.Services
{
    public class HomeDocumentStore
    {
        public const long MaxBytes = 20L * 1024 * 1024;

        private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
        };

        private readonly string? _folder;
        private readonly ILogger<HomeDocumentStore> _logger;

        public HomeDocumentStore(IConfiguration config, IWebHostEnvironment env, ILogger<HomeDocumentStore> logger)
        {
            _logger = logger;
            string? configured = config["Home:DocumentFolder"];
            string path = string.IsNullOrWhiteSpace(configured) ? Path.Combine(env.ContentRootPath, "App_Data", "Uploads", "Documents") : configured.Trim();
            try
            {
                _folder = Path.GetFullPath(path);
                if (!Directory.Exists(_folder)) Directory.CreateDirectory(_folder);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Home document folder {Folder} cannot be used.", path);
                _folder = null;
            }
        }

        public bool Enabled => _folder != null;

        public async Task<(string? FileName, string? ContentType, string? Error)> SaveAsync(IFormFile file, string category)
        {
            if (_folder == null) return (null, null, "Document storage is not available on this server.");
            if (file == null || file.Length <= 0) return (null, null, "The file is empty.");
            if (file.Length > MaxBytes) return (null, null, "The file is too big (maximum 20 MB).");
            string ext = Path.GetExtension(file.FileName ?? "");
            if (!Types.TryGetValue(ext, out var contentType)) return (null, null, "Only PDF or Word files (.pdf, .doc, .docx) can be uploaded.");

            var head = new byte[8];
            await using (var s = file.OpenReadStream()) { _ = await s.ReadAsync(head.AsMemory(0, head.Length)); }
            bool ok = ext.ToLowerInvariant() switch
            {
                ".pdf" => head[0] == 0x25 && head[1] == 0x50 && head[2] == 0x44 && head[3] == 0x46,                    // %PDF
                ".docx" => head[0] == 0x50 && head[1] == 0x4B && head[2] == 0x03 && head[3] == 0x04,                   // PK.. (zip)
                ".doc" => head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0 && head[4] == 0xA1, // OLE
                _ => false
            };
            if (!ok) return (null, null, "The file content is not a valid " + ext.TrimStart('.').ToUpperInvariant() + " document.");

            string name = $"{category}_{DateTime.Now:yyyyMMddHHmmssfff}_{Guid.NewGuid().ToString("N")[..6]}{ext.ToLowerInvariant()}";
            try
            {
                await using var stream = new FileStream(Path.Combine(_folder, name), FileMode.CreateNew, FileAccess.Write);
                await file.CopyToAsync(stream);
                return (name, contentType, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Home document could not be saved.");
                return (null, null, "The file could not be saved. Please try again.");
            }
        }

        /// <summary>Full path of a stored file (only inside the folder), or null</summary>
        public string? Find(string? storedName)
        {
            if (_folder == null || string.IsNullOrWhiteSpace(storedName)) return null;
            string full = Path.GetFullPath(Path.Combine(_folder, Path.GetFileName(storedName)));
            return full.StartsWith(_folder, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
        }
    }
}
