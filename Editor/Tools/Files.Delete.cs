#pragma warning disable CS8632
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using com.MiAO.MCP.Common;
using com.MiAO.MCP.Utils;
using com.IvanMurzak.ReflectorNet.Utils;
using UnityEditor;
using UnityEngine;

namespace com.MiAO.MCP.Essential.Tools
{
    public partial class Tool_Files
    {
        [McpPluginTool
        (
            "Files_Delete",
            Title = "Delete Files"
        )]
        [Description(@"Safely delete files from the Unity project with comprehensive validation and backup options.
- Security validation prevents path traversal and protects critical files
- Backup functionality for safe recovery
- Unity asset database integration with meta file handling
- Batch deletion support for multiple files
- Dry run mode to preview deletions before execution")]
        public string DeleteFiles
        (
            [Description("File paths to delete (relative to project root). Example: ['Assets/Scripts/OldScript.cs', 'Assets/Data/temp.json']")]
            string[] filePaths,
            [Description("Whether to create backup before deletion (default: true)")]
            bool createBackup = true,
            [Description("Backup directory path (default: 'Backups/DeletedFiles')")]
            string backupPath = "Backups/DeletedFiles",
            [Description("Dry run mode - show what would be deleted without actually deleting (default: false)")]
            bool dryRun = false,
            [Description("Force deletion of read-only files (default: false)")]
            bool forceDelete = false,
            [Description("Delete associated meta files for Unity assets (default: true)")]
            bool deleteMetaFiles = true,
            [Description("Automatically refresh AssetDatabase after deletion (default: true)")]
            bool refreshAssets = true,
            [Description("Allow deletion of critical file types (.csproj, .sln, etc.) - USE WITH CAUTION (default: false)")]
            bool allowCriticalFiles = false,
            [Description("Maximum file size in MB to delete without additional confirmation (default: 10MB)")]
            int maxFileSizeMB = 10
        )
        {
            return MainThread.Instance.Run(() =>
            {
                try
                {
                    return DeleteFilesInternal(filePaths, createBackup, backupPath, dryRun, 
                        forceDelete, deleteMetaFiles, refreshAssets, allowCriticalFiles, maxFileSizeMB);
                }
                catch (Exception ex)
                {
                    return $"[Error] File deletion failed: {ex.Message}";
                }
            });
        }

        private string DeleteFilesInternal(string[] filePaths, bool createBackup, string backupPath, 
            bool dryRun, bool forceDelete, bool deleteMetaFiles, bool refreshAssets, 
            bool allowCriticalFiles, int maxFileSizeMB)
        {
            // Validate inputs
            if (filePaths == null || filePaths.Length == 0)
                return DeleteError.NoFilesSpecified();

            var projectRoot = Application.dataPath.Replace("/Assets", "");
            projectRoot = Path.GetFullPath(projectRoot);
            var maxSize = maxFileSizeMB * 1024 * 1024; // Convert to bytes
            var validationResults = new List<FileValidationResult>();
            var backupOperations = new List<BackupOperation>();

            // Validate all files first
            foreach (var filePath in filePaths)
            {
                var result = ValidateFileForDeletion(filePath, projectRoot, allowCriticalFiles, maxSize);
                validationResults.Add(result);
            }

            // Check if any validation failed
            var failedValidations = validationResults.Where(r => !r.IsValid).ToList();
            if (failedValidations.Any())
            {
                return FormatValidationErrors(failedValidations);
            }

            // Get valid files to process
            var validFiles = validationResults.Where(r => r.IsValid).ToList();
            
            if (!validFiles.Any())
                return DeleteError.NoValidFilesToDelete();

            // Dry run mode - show what would happen
            if (dryRun)
            {
                return FormatDryRunResults(validFiles, deleteMetaFiles);
            }

            // Create backups if requested
            if (createBackup)
            {
                var backupResult = CreateBackups(validFiles, backupPath, projectRoot);
                if (!backupResult.Success)
                    return backupResult.ErrorMessage;
                backupOperations = backupResult.Operations;
            }

            // Perform actual deletions
            var deletionResults = PerformDeletions(validFiles, forceDelete, deleteMetaFiles);

            // Refresh asset database if requested
            if (refreshAssets)
            {
                AssetDatabase.Refresh();
            }

            return FormatDeletionResults(deletionResults, backupOperations, createBackup);
        }

        private FileValidationResult ValidateFileForDeletion(string filePath, string projectRoot, 
            bool allowCriticalFiles, long maxSize)
        {
            var result = new FileValidationResult { FilePath = filePath };

            try
            {
                // Basic path validation
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    result.Error = "File path is empty";
                    return result;
                }

                // Normalize path
                filePath = filePath.Replace('\\', '/').Trim();
                
                // Security validation - prevent path traversal
                if (filePath.Contains(".."))
                {
                    result.Error = "Path traversal detected - '..' not allowed in file paths";
                    return result;
                }

                // Get full path
                var fullPath = Path.IsPathRooted(filePath) ? filePath : Path.Combine(projectRoot, filePath);
                fullPath = Path.GetFullPath(fullPath);

                // Ensure path is within project directory
                if (!fullPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                {
                    result.Error = "File path must be within the project directory";
                    return result;
                }

                // Check if file exists
                if (!File.Exists(fullPath))
                {
                    result.Error = "File does not exist";
                    return result;
                }

                var fileInfo = new FileInfo(fullPath);
                result.FullPath = fullPath;
                result.FileInfo = fileInfo;

                // Check file size
                if (fileInfo.Length > maxSize)
                {
                    result.RequiresConfirmation = true;
                    result.ConfirmationReason = $"File is large ({fileInfo.Length / (1024 * 1024)}MB)";
                }

                // Check if it's a critical file
                var extension = fileInfo.Extension.ToLower();
                if (IsCriticalFile(extension, fileInfo.Name) && !allowCriticalFiles)
                {
                    result.Error = $"Critical file type '{extension}' - use allowCriticalFiles=true to override";
                    return result;
                }

                // Check if file is read-only
                if (fileInfo.IsReadOnly)
                {
                    result.RequiresForceDelete = true;
                }

                // Check if it's a Unity asset (for meta file handling)
                result.IsUnityAsset = IsUnityAsset(filePath);

                result.IsValid = true;
                return result;
            }
            catch (Exception ex)
            {
                result.Error = $"Validation failed: {ex.Message}";
                return result;
            }
        }

        private bool IsCriticalFile(string extension, string fileName)
        {
            var criticalExtensions = new HashSet<string> 
            { 
                ".csproj", ".sln", ".dll", ".exe", ".meta"
            };

            var criticalFileNames = new HashSet<string>
            {
                "Assembly-CSharp.csproj",
                "manifest.json",
                "packages-lock.json"
            };

            return criticalExtensions.Contains(extension) || 
                   criticalFileNames.Contains(fileName, StringComparer.OrdinalIgnoreCase);
        }

        private bool IsUnityAsset(string filePath)
        {
            return filePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                   filePath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);
        }

        private BackupResult CreateBackups(List<FileValidationResult> validFiles, string backupPath, string projectRoot)
        {
            var result = new BackupResult { Operations = new List<BackupOperation>() };
            
            try
            {
                var fullBackupPath = Path.Combine(projectRoot, backupPath);
                var timestampFolder = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var sessionBackupPath = Path.Combine(fullBackupPath, timestampFolder);

                // Create backup directory
                if (!Directory.Exists(sessionBackupPath))
                {
                    Directory.CreateDirectory(sessionBackupPath);
                }

                foreach (var file in validFiles)
                {
                    var relativePath = Path.GetRelativePath(projectRoot, file.FullPath);
                    var backupFilePath = Path.Combine(sessionBackupPath, relativePath);
                    
                    // Create backup subdirectories if needed
                    var backupDir = Path.GetDirectoryName(backupFilePath);
                    if (!string.IsNullOrEmpty(backupDir) && !Directory.Exists(backupDir))
                    {
                        Directory.CreateDirectory(backupDir);
                    }

                    // Copy file to backup location
                    File.Copy(file.FullPath, backupFilePath, true);

                    var operation = new BackupOperation
                    {
                        OriginalPath = file.FullPath,
                        BackupPath = backupFilePath,
                        Success = true
                    };
                    result.Operations.Add(operation);
                }

                result.Success = true;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"[Error] Backup creation failed: {ex.Message}";
                return result;
            }
        }

        private List<DeletionResult> PerformDeletions(List<FileValidationResult> validFiles, 
            bool forceDelete, bool deleteMetaFiles)
        {
            var results = new List<DeletionResult>();

            foreach (var file in validFiles)
            {
                var result = new DeletionResult { FilePath = file.FilePath, FullPath = file.FullPath };

                try
                {
                    // Handle read-only files
                    if (file.RequiresForceDelete && forceDelete)
                    {
                        File.SetAttributes(file.FullPath, FileAttributes.Normal);
                    }
                    else if (file.RequiresForceDelete && !forceDelete)
                    {
                        result.Success = false;
                        result.Error = "File is read-only - use forceDelete=true to override";
                        results.Add(result);
                        continue;
                    }

                    // Delete the main file
                    if (file.IsUnityAsset)
                    {
                        // Use Unity's asset deletion for proper handling
                        var assetPath = file.FilePath;
                        if (AssetDatabase.DeleteAsset(assetPath))
                        {
                            result.Success = true;
                            result.UsedUnityAssetDatabase = true;
                        }
                        else
                        {
                            result.Success = false;
                            result.Error = "Unity AssetDatabase deletion failed";
                        }
                    }
                    else
                    {
                        // Direct file system deletion for non-Unity files
                        File.Delete(file.FullPath);
                        result.Success = true;
                    }

                    // Delete meta file if requested and exists
                    if (deleteMetaFiles && result.Success)
                    {
                        var metaPath = file.FullPath + ".meta";
                        if (File.Exists(metaPath))
                        {
                            try
                            {
                                File.Delete(metaPath);
                                result.MetaFileDeleted = true;
                            }
                            catch (Exception metaEx)
                            {
                                result.MetaFileError = $"Meta file deletion failed: {metaEx.Message}";
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.Error = ex.Message;
                }

                results.Add(result);
            }

            return results;
        }

        private string FormatValidationErrors(List<FileValidationResult> failedValidations)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[Error] File validation failed for the following files:");
            
            foreach (var failure in failedValidations)
            {
                sb.AppendLine($"- {failure.FilePath}: {failure.Error}");
            }

            return sb.ToString();
        }

        private string FormatDryRunResults(List<FileValidationResult> validFiles, bool deleteMetaFiles)
        {
            var output = new
            {
                DryRun = true,
                FilesToDelete = validFiles.Select(f => new
                {
                    Path = f.FilePath,
                    Size = f.FileInfo?.Length ?? 0,
                    IsReadOnly = f.RequiresForceDelete,
                    IsUnityAsset = f.IsUnityAsset,
                    RequiresConfirmation = f.RequiresConfirmation,
                    ConfirmationReason = f.ConfirmationReason,
                    MetaFileExists = File.Exists(f.FullPath + ".meta"),
                    WillDeleteMetaFile = deleteMetaFiles && File.Exists(f.FullPath + ".meta")
                }).ToList(),
                Summary = new
                {
                    TotalFiles = validFiles.Count,
                    TotalSizeBytes = validFiles.Sum(f => f.FileInfo?.Length ?? 0),
                    ReadOnlyFiles = validFiles.Count(f => f.RequiresForceDelete),
                    UnityAssets = validFiles.Count(f => f.IsUnityAsset),
                    MetaFilesToDelete = deleteMetaFiles ? validFiles.Count(f => File.Exists(f.FullPath + ".meta")) : 0
                }
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Dry Run] The following files would be deleted:\n\n{json}";
        }

        private string FormatDeletionResults(List<DeletionResult> deletionResults, 
            List<BackupOperation> backupOperations, bool createBackup)
        {
            var successCount = deletionResults.Count(r => r.Success);
            var failureCount = deletionResults.Count(r => !r.Success);
            var metaFilesDeleted = deletionResults.Count(r => r.MetaFileDeleted);

            var output = new
            {
                Success = failureCount == 0,
                Summary = new
                {
                    TotalFiles = deletionResults.Count,
                    SuccessfulDeletions = successCount,
                    FailedDeletions = failureCount,
                    MetaFilesDeleted = metaFilesDeleted,
                    BackupCreated = createBackup,
                    BackupCount = backupOperations.Count
                },
                Results = deletionResults.Select(r => new
                {
                    Path = r.FilePath,
                    Success = r.Success,
                    Error = r.Error,
                    UsedUnityAssetDatabase = r.UsedUnityAssetDatabase,
                    MetaFileDeleted = r.MetaFileDeleted,
                    MetaFileError = r.MetaFileError
                }).ToList(),
                BackupInfo = createBackup ? new
                {
                    BackupOperations = backupOperations.Select(b => new
                    {
                        OriginalPath = Path.GetRelativePath(Application.dataPath.Replace("/Assets", ""), b.OriginalPath),
                        BackupPath = Path.GetRelativePath(Application.dataPath.Replace("/Assets", ""), b.BackupPath),
                        Success = b.Success
                    }).ToList()
                } : null
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            var status = failureCount == 0 ? "Success" : "Partial Success";
            var message = failureCount == 0 
                ? $"Successfully deleted {successCount} file(s)"
                : $"Deleted {successCount} file(s), {failureCount} failed";

            return $"[{status}] {message}\n\n{json}";
        }

        // Data structures for deletion functionality
        public class FileValidationResult
        {
            public string FilePath { get; set; } = "";
            public string FullPath { get; set; } = "";
            public FileInfo? FileInfo { get; set; }
            public bool IsValid { get; set; }
            public string? Error { get; set; }
            public bool RequiresForceDelete { get; set; }
            public bool RequiresConfirmation { get; set; }
            public string? ConfirmationReason { get; set; }
            public bool IsUnityAsset { get; set; }
        }

        public class DeletionResult
        {
            public string FilePath { get; set; } = "";
            public string FullPath { get; set; } = "";
            public bool Success { get; set; }
            public string? Error { get; set; }
            public bool UsedUnityAssetDatabase { get; set; }
            public bool MetaFileDeleted { get; set; }
            public string? MetaFileError { get; set; }
        }

        public class BackupOperation
        {
            public string OriginalPath { get; set; } = "";
            public string BackupPath { get; set; } = "";
            public bool Success { get; set; }
        }

        public class BackupResult
        {
            public bool Success { get; set; }
            public string? ErrorMessage { get; set; }
            public List<BackupOperation> Operations { get; set; } = new();
        }

        public static class DeleteError
        {
            public static string NoFilesSpecified()
                => "[Error] No files specified for deletion. Please provide an array of file paths.";

            public static string NoValidFilesToDelete()
                => "[Error] No valid files found to delete after validation.";

            public static string PathTraversalAttempt(string path)
                => $"[Error] Path traversal attempt detected in '{path}'. Relative paths with '..' are not allowed for security reasons.";

            public static string FileNotFound(string path)
                => $"[Error] File not found: '{path}'";

            public static string FileInUse(string path)
                => $"[Error] File '{path}' is in use and cannot be deleted. Close any applications using this file and try again.";

            public static string ReadOnlyFile(string path)
                => $"[Error] File '{path}' is read-only. Use forceDelete=true to override.";

            public static string CriticalFile(string path)
                => $"[Error] File '{path}' is a critical file type. Use allowCriticalFiles=true to override (USE WITH CAUTION).";

            public static string InvalidPath(string path)
                => $"[Error] Invalid file path '{path}'. Path must be within the project directory.";

            public static string BackupFailed(string reason)
                => $"[Error] Backup creation failed: {reason}";
        }
    }
}
