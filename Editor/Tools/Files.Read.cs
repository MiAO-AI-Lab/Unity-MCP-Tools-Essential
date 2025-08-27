#pragma warning disable CS8632
using System;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using com.IvanMurzak.ReflectorNet.Utils;
using com.MiAO.MCP.Common;
using com.MiAO.MCP.Utils;
using UnityEditor;
using UnityEngine;
using System.Collections.Generic;
using System.Linq;

namespace com.MiAO.MCP.Essential.Tools
{
    public partial class Tool_Files
    {
        [McpPluginTool
        (
            "Files_Read",
            Title = "Read File Content"
        )]
        [Description(@"Read and display file contents with comprehensive metadata and encoding support.
- Read text and binary files with proper encoding detection
- Display file metadata (size, dates, attributes)
- Handle different text encodings (UTF-8, UTF-8-BOM, ASCII)
- Support for large files with size limits
- Unity asset integration and validation
- Binary file detection and handling")]
        public string ReadFile
        (
            [Description("File path to read (relative to project root). Example: 'Assets/Scripts/PlayerController.cs'")]
            string filePath,
            [Description("Text encoding for reading. Options: 'auto', 'utf8', 'utf8-bom', 'ascii' (default: 'auto')")]
            string encoding = "auto",
            [Description("Maximum file size in MB to read (default: 10MB)")]
            int maxSizeMB = 10,
            [Description("Include detailed file metadata in results (default: true)")]
            bool includeMetadata = true,
            [Description("Show line numbers in content output (default: false)")]
            bool showLineNumbers = false,
            [Description("Maximum number of lines to display (0 for all lines, default: 0)")]
            int maxLines = 0,
            [Description("Start reading from this line number (1-based, default: 1)")]
            int startLine = 1
        )
        {
            return MainThread.Instance.Run(() =>
            {
                try
                {
                    return ReadFileInternal(filePath, encoding, maxSizeMB, includeMetadata, showLineNumbers, maxLines, startLine);
                }
                catch (Exception ex)
                {
                    return $"[Error] File reading failed: {ex.Message}";
                }
            });
        }

        private string ReadFileInternal(string filePath, string encoding, int maxSizeMB, bool includeMetadata, 
            bool showLineNumbers, int maxLines, int startLine)
        {
            // Validate inputs
            if (string.IsNullOrWhiteSpace(filePath))
                return ReadError.EmptyFilePath();

            if (maxSizeMB <= 0)
                return ReadError.InvalidMaxSize(maxSizeMB);

            if (startLine < 1)
                return ReadError.InvalidStartLine(startLine);

            // Normalize path
            filePath = filePath.Replace('\\', '/').Trim();
            
            // Security validation
            if (filePath.Contains(".."))
                return ReadError.PathTraversalAttempt(filePath);

            // Determine full path
            var projectRoot = Application.dataPath.Replace("/Assets", "");
            projectRoot = Path.GetFullPath(projectRoot);
            var fullPath = Path.IsPathRooted(filePath) ? filePath : Path.Combine(projectRoot, filePath);
            fullPath = Path.GetFullPath(fullPath);

            // Ensure path is within project directory
            if (!fullPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                return ReadError.InvalidPath(filePath);

            // Check if file exists
            if (!File.Exists(fullPath))
                return ReadError.FileNotFound(filePath);

            // Get file info
            var fileInfo = new FileInfo(fullPath);
            var maxSizeBytes = (long)maxSizeMB * 1024 * 1024;

            // Check file size
            if (fileInfo.Length > maxSizeBytes)
                return ReadError.FileTooLarge(filePath, fileInfo.Length, maxSizeBytes);

            // Determine if it's a text file
            var isTextFile = FileUtils.IsTextFile(fileInfo.Extension);
            var relativePath = FileUtils.GetRelativePath(projectRoot, fullPath);

            // Read file content
            var readResult = new FileReadResult
            {
                FilePath = filePath,
                RelativePath = relativePath,
                FileSize = fileInfo.Length,
                LastModified = fileInfo.LastWriteTime,
                IsTextFile = isTextFile,
                IsUnityAsset = FileUtils.IsUnityAsset(relativePath)
            };

            if (includeMetadata)
            {
                readResult.Metadata = FileUtils.CreateFileMetadata(fileInfo, projectRoot);
            }

            if (isTextFile)
            {
                // Read text file
                var encodingToUse = GetEncoding(encoding, fullPath);
                var content = File.ReadAllText(fullPath, encodingToUse);
                var lines = content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

                // Apply line filtering
                var startIndex = Math.Max(0, startLine - 1);
                var endIndex = lines.Length;
                
                if (maxLines > 0)
                {
                    endIndex = Math.Min(endIndex, startIndex + maxLines);
                }

                var selectedLines = lines.Skip(startIndex).Take(endIndex - startIndex).ToArray();
                
                if (showLineNumbers)
                {
                    var numberedLines = new List<string>();
                    for (int i = 0; i < selectedLines.Length; i++)
                    {
                        var lineNumber = startIndex + i + 1;
                        numberedLines.Add($"{lineNumber,6}: {selectedLines[i]}");
                    }
                    readResult.Content = string.Join(Environment.NewLine, numberedLines);
                }
                else
                {
                    readResult.Content = string.Join(Environment.NewLine, selectedLines);
                }

                readResult.TotalLines = lines.Length;
                readResult.LinesRead = selectedLines.Length;
                readResult.StartLine = startIndex + 1;
                readResult.EndLine = endIndex;
                readResult.Encoding = encodingToUse.EncodingName;
            }
            else
            {
                // Binary file
                readResult.Content = "[Binary file - content not displayed]";
                readResult.IsBinary = true;
            }

            // Format output
            return FormatReadResult(readResult);
        }

        private Encoding GetEncoding(string encodingName, string filePath)
        {
            return encodingName.ToLower() switch
            {
                "auto" => DetectEncoding(filePath),
                "utf8-bom" => new UTF8Encoding(true),
                "ascii" => Encoding.ASCII,
                "utf8" or _ => new UTF8Encoding(false)
            };
        }

        private Encoding DetectEncoding(string filePath)
        {
            try
            {
                // Read first few bytes to detect BOM
                var bytes = new byte[4];
                using (var stream = File.OpenRead(filePath))
                {
                    var bytesRead = stream.Read(bytes, 0, 4);
                    if (bytesRead >= 3)
                    {
                        // Check for UTF-8 BOM
                        if (bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                            return new UTF8Encoding(true);
                    }
                    if (bytesRead >= 2)
                    {
                        // Check for UTF-16 LE BOM
                        if (bytes[0] == 0xFF && bytes[1] == 0xFE)
                            return Encoding.Unicode;
                        // Check for UTF-16 BE BOM
                        if (bytes[0] == 0xFE && bytes[1] == 0xFF)
                            return Encoding.BigEndianUnicode;
                    }
                }
            }
            catch
            {
                // Fall back to default encoding
            }

            // Default to UTF-8 without BOM
            return new UTF8Encoding(false);
        }



        private string FormatReadResult(FileReadResult result)
        {
            var output = new
            {
                Success = true,
                File = new
                {
                    Path = result.RelativePath,
                    Size = result.FileSize,
                    LastModified = result.LastModified,
                    IsTextFile = result.IsTextFile,
                    IsUnityAsset = result.IsUnityAsset,
                    IsBinary = result.IsBinary
                },
                Content = new
                {
                    Text = result.Content,
                    TotalLines = result.TotalLines,
                    LinesRead = result.LinesRead,
                    StartLine = result.StartLine,
                    EndLine = result.EndLine,
                    Encoding = result.Encoding
                },
                Metadata = result.Metadata
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            var summary = $"[Success] File read successfully: {result.RelativePath}";
            if (result.IsTextFile)
            {
                summary += $" ({result.LinesRead} lines read, {result.TotalLines} total lines)";
            }
            summary += $"\nSize: {result.FileSize} bytes";

            return $"{summary}\n\n{json}";
        }

        // Data structures for file reading functionality
        public class FileReadResult
        {
            public string FilePath { get; set; } = "";
            public string RelativePath { get; set; } = "";
            public long FileSize { get; set; }
            public DateTime LastModified { get; set; }
            public bool IsTextFile { get; set; }
            public bool IsBinary { get; set; }
            public bool IsUnityAsset { get; set; }
            public string? Content { get; set; }
            public int TotalLines { get; set; }
            public int LinesRead { get; set; }
            public int StartLine { get; set; }
            public int EndLine { get; set; }
            public string? Encoding { get; set; }
            public FileMetadata? Metadata { get; set; }
        }



        public static class ReadError
        {
            public static string EmptyFilePath()
                => "[Error] File path is empty. Please provide a valid file path.";

            public static string InvalidPath(string path)
                => $"[Error] Invalid file path '{path}'. Path must be within the project directory.";

            public static string FileNotFound(string path)
                => $"[Error] File not found: '{path}'";

            public static string FileTooLarge(string path, long actualSize, long maxSize)
                => $"[Error] File '{path}' is too large ({actualSize} bytes, max: {maxSize} bytes). Increase maxSizeMB parameter.";

            public static string InvalidMaxSize(int maxSize)
                => $"[Error] Invalid max size: {maxSize}MB. Must be greater than 0.";

            public static string InvalidStartLine(int startLine)
                => $"[Error] Invalid start line: {startLine}. Must be 1 or greater.";

            public static string PathTraversalAttempt(string path)
                => $"[Error] Path traversal attempt detected in '{path}'. Relative paths with '..' are not allowed for security reasons.";
        }
    }
}
