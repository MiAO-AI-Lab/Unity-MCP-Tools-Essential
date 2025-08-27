#pragma warning disable CS8632 // The annotation for nullable reference types should only be used in code within a '#nullable' annotations context.
using System;
using System.Collections.Generic;
using System.IO;
using com.MiAO.MCP.Common;

namespace com.MiAO.MCP.Essential.Tools
{
    [McpPluginToolType]
    public partial class Tool_Files
    {
        public static class Error
        {
            public static string EmptyFilePath()
                => "[Error] File path is empty. Please provide a valid path. Example: 'Assets/Scripts/NewScript.cs' or 'Assets/Data/config.json'.";

            public static string EmptyFileName()
                => "[Error] File name is empty. Please provide a valid file name. Example: 'NewScript.cs' or 'config.json'.";

            public static string EmptyFileContent()
                => "[Error] File content is empty. Please provide content for the file.";

            public static string InvalidPath(string path)
                => $"[Error] Invalid file path '{path}'. Path must be within the project directory.";

            public static string FileAlreadyExists(string path)
                => $"[Error] File already exists at '{path}'. Use overwrite=true to replace existing file.";

            public static string DirectoryCreationFailed(string directory, string message)
                => $"[Error] Failed to create directory '{directory}': {message}";

            public static string FileCreationFailed(string path, string message)
                => $"[Error] Failed to create file '{path}': {message}";

            public static string InvalidFileExtension(string extension)
                => $"[Error] Invalid or potentially unsafe file extension '{extension}'. Allowed extensions: .cs, .js, .json, .txt, .md, .xml, .yaml, .yml, .asmdef, .unity, .asset, .prefab, .mat, .shader, .cginc, .hlsl, .compute";

            public static string PathTraversalAttempt(string path)
                => $"[Error] Path traversal attempt detected in '{path}'. Relative paths with '..' are not allowed for security reasons.";

            public static string FileNameContainsInvalidCharacters(string fileName)
                => $"[Error] File name '{fileName}' contains invalid characters. Avoid: < > : \" | ? * and control characters.";

            // Delete operation specific errors
            public static string FileNotFoundForDeletion(string path)
                => $"[Error] Cannot delete file '{path}' - file does not exist.";

            public static string FileInUse(string path)
                => $"[Error] Cannot delete file '{path}' - file is currently in use. Close any applications using this file and try again.";

            public static string ReadOnlyFileDeleteAttempt(string path)
                => $"[Error] Cannot delete read-only file '{path}'. Use forceDelete=true to override.";

            public static string CriticalFileDeleteAttempt(string path)
                => $"[Error] Cannot delete critical file '{path}'. This file type is protected. Use allowCriticalFiles=true to override (USE WITH CAUTION).";

            public static string DeletionPermissionDenied(string path)
                => $"[Error] Permission denied when attempting to delete '{path}'. Check file permissions and ensure the file is not in use.";

            public static string BackupCreationFailed(string reason)
                => $"[Error] Failed to create backup before deletion: {reason}";

            // Edit operation specific errors
            public static string NoEditOperationsSpecified()
                => "[Error] No edit operations specified. Please provide an array of operations to perform.";

            public static string FileWriteFailedDuringEdit(string path, string reason)
                => $"[Error] Failed to write changes to file '{path}' during editing: {reason}";

            public static string InvalidEditOperation(string operation)
                => $"[Error] Invalid edit operation type '{operation}'. Valid types: findReplace, insertLine, deleteLine, modifyLine, append, prepend, insertAtPosition, replaceSection";

            public static string EditLineOutOfRange(int lineNumber, int maxLines)
                => $"[Error] Line number {lineNumber} is out of range for editing. File has {maxLines} lines (valid range: 1-{maxLines}).";

            public static string EditPositionOutOfRange(int position, int maxPosition)
                => $"[Error] Character position {position} is out of range for editing. File has {maxPosition} characters (valid range: 0-{maxPosition}).";

            public static string InvalidRegexPattern(string pattern, string error)
                => $"[Error] Invalid regular expression pattern '{pattern}': {error}";

            public static string FileTooLargeForEdit(long fileSizeBytes, int maxSizeMB)
                => $"[Error] File too large for editing ({fileSizeBytes / (1024 * 1024)}MB). Maximum allowed size: {maxSizeMB}MB";

            // FileSystem operation specific errors
            public static string InvalidFileSystemOperation(string operation)
                => $"[Error] Invalid file system operation '{operation}'. Valid operations: copy, move, rename, createDirectory, deleteDirectory, getMetadata, listContents";

            public static string FileSystemSourceNotFound(string path)
                => $"[Error] Source path '{path}' does not exist.";

            public static string FileSystemDestinationExists(string path)
                => $"[Error] Destination '{path}' already exists. Use overwrite=true to replace.";

            public static string DirectoryNotFound(string path)
                => $"[Error] Directory '{path}' does not exist.";

            public static string DirectoryAlreadyExists(string path)
                => $"[Error] Directory '{path}' already exists.";

            public static string FileSystemDirectoryCreationFailed(string path, string reason)
                => $"[Error] Failed to create directory '{path}': {reason}";

            public static string DirectoryDeletionFailed(string path, string reason)
                => $"[Error] Failed to delete directory '{path}': {reason}";

            public static string FileSystemOperationFailed(string operation, string path, string reason)
                => $"[Error] {operation} operation failed for '{path}': {reason}";

            public static string FileSystemListContentsFailed(string path, string reason)
                => $"[Error] Failed to list contents of '{path}': {reason}";

            public static string FileSystemBackupFailed(string reason)
                => $"[Error] Failed to create backup for file system operation: {reason}";
        }

        // Shared utility methods for file operations
        public static class FileUtils
        {
            public static bool IsTextFile(string extension)
            {
                var textExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".cs", ".js", ".json", ".txt", ".md", ".xml", ".yaml", ".yml", 
                    ".asmdef", ".shader", ".cginc", ".hlsl", ".compute", ".cfg", 
                    ".ini", ".log", ".py", ".cpp", ".h", ".hpp", ".c", ".html", 
                    ".css", ".scss", ".sass", ".less", ".sql", ".php", ".rb", 
                    ".java", ".kt", ".swift", ".go", ".rs", ".ts", ".jsx", ".tsx",
                    ".vue", ".svelte", ".bat", ".sh", ".ps1", ".gitignore", ".gitattributes",
                    ".unity", ".asset", ".prefab", ".mat"
                };
                return textExtensions.Contains(extension);
            }

            public static bool IsUnityAsset(string relativePath)
            {
                return relativePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                       relativePath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
            }

            public static FileMetadata CreateFileMetadata(FileInfo fileInfo, string projectRoot)
            {
                var relativePath = Path.GetRelativePath(projectRoot, fileInfo.FullName);
                return new FileMetadata
                {
                    RelativePath = relativePath,
                    FullPath = fileInfo.FullName,
                    Name = fileInfo.Name,
                    Extension = fileInfo.Extension,
                    Size = fileInfo.Length,
                    CreationTime = fileInfo.CreationTime,
                    LastWriteTime = fileInfo.LastWriteTime,
                    LastAccessTime = fileInfo.LastAccessTime,
                    Attributes = fileInfo.Attributes.ToString(),
                    IsReadOnly = fileInfo.IsReadOnly,
                    IsUnityAsset = IsUnityAsset(relativePath)
                };
            }

            public static string GetRelativePath(string basePath, string fullPath)
            {
                try
                {
                    return Path.GetRelativePath(basePath, fullPath);
                }
                catch
                {
                    return fullPath;
                }
            }
        }

        // Shared data structures
        public class FileMetadata
        {
            public string RelativePath { get; set; } = "";
            public string FullPath { get; set; } = "";
            public string Name { get; set; } = "";
            public string Extension { get; set; } = "";
            public long Size { get; set; }
            public DateTime CreationTime { get; set; }
            public DateTime LastWriteTime { get; set; }
            public DateTime LastAccessTime { get; set; }
            public string Attributes { get; set; } = "";
            public bool IsReadOnly { get; set; }
            public bool IsUnityAsset { get; set; }
        }
    }
}
