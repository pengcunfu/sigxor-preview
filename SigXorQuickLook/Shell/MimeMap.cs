namespace SigXorQuickLook.Shell;

/// <summary>按扩展名映射 MIME 类型（预览资源响应头使用）。</summary>
internal static class MimeMap
{
    public static string ForPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        // 音频
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".flac" => "audio/flac",
        ".ogg" or ".oga" or ".opus" => "audio/ogg",
        ".m4a" or ".aac" => "audio/mp4",
        ".wma" => "audio/x-ms-wma",
        ".aif" or ".aiff" => "audio/aiff",
        // 视频
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".ogv" => "video/ogg",
        ".mov" => "video/quicktime",
        ".mkv" => "video/x-matroska",
        ".avi" => "video/x-msvideo",
        ".wmv" => "video/x-ms-wmv",
        ".mpg" or ".mpeg" => "video/mpeg",
        // 文档与网页
        ".pdf" => "application/pdf",
        ".svg" => "image/svg+xml",
        ".html" or ".htm" or ".xhtml" => "text/html; charset=utf-8",
        ".docx" or ".docm" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" or ".xlsm" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".xls" => "application/vnd.ms-excel",
        ".pptx" or ".pptm" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".ppt" or ".pps" or ".ppsx" or ".ppsm" => "application/vnd.ms-powerpoint",
        // 图片
        ".png" => "image/png",
        ".jpg" or ".jpeg" or ".jfif" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        ".ico" => "image/x-icon",
        ".tif" or ".tiff" => "image/tiff",
        ".heic" or ".heif" => "image/heic",
        // 字体
        ".ttf" => "font/ttf",
        ".otf" => "font/otf",
        ".ttc" => "font/collection",
        ".woff" => "font/woff",
        ".woff2" => "font/woff2",
        // 文本
        ".txt" or ".log" or ".md" or ".markdown" or ".csv" or ".tsv" or ".json" or ".xml" or ".css"
            or ".js" or ".ts" or ".yaml" or ".yml" or ".toml" or ".ini" or ".cs" => "text/plain; charset=utf-8",
        _ => "application/octet-stream",
    };
}
