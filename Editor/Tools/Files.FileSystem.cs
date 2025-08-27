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
            "Files_FileSystem",
            Title = "File System Operations"
        )]
        [Description(@"Perform core file system operations including copy, move, rename, and directory management.
- Copy files and directories with conflict resolution
- Move and rename files and directories safely
- Create and delete directory structures
- Backup functionality and dry run mode for safety
- Unity integration with asset database handling")]
        public string FileSystemOperations
        (
            [Description("Operation type: 'copy', 'move', 'rename', 'createDirectory', 'deleteDirectory'")]
            string operation,
            [Description("Source path for copy/move operations, or target path for other operations")]
            string sourcePath,
            [Description("Destination path for copy/move/rename operations")]
            string? destinationPath = null,
            [Description("New name for rename operations")]
            string? newName = null,
            [Description("Whether to overwrite existing files/directories (default: false)")]
            bool overwrite = false,
            [Description("Whether to copy/move directories recursively (default: true)")]
            bool recursive = true,
            [Description("Whether to preserve file timestamps and attributes (default: true)")]
            bool preserveAttributes = true,
            [Description("Whether to create backup before operations (default: true)")]
            bool createBackup = true,
            [Description("Backup directory path (default: 'Backups/FileSystemOps')")]
            string backupPath = "Backups/FileSystemOps",
            [Description("Dry run mode - show what would happen without executing (default: false)")]
            bool dryRun = false,
            [Description("Whether to automatically refresh AssetDatabase after operations (default: true)")]
            bool refreshAssets = true
        )
        {
            return MainThread.Instance.Run(() =>
            {
                try
                {
                    return FileSystemOperationsInternal(operation, sourcePath, destinationPath, newName,
                        overwrite, recursive, preserveAttributes, createBackup, backupPath, dryRun, refreshAssets);
                }
                catch (Exception ex)
                {
                    return $"[Error] File system operation failed: {ex.Message}";
                }
            });
        }

        private string FileSystemOperationsInternal(string operation, string sourcePath, string? destinationPath,
            string? newName, bool overwrite, bool recursive, bool preserveAttributes, bool createBackup,
            string backupPath, bool dryRun, bool refreshAssets)
        {
            // Validate operation type
            var validOperations = new[] { "copy", "move", "rename", "createdirectory", "deletedirectory" };
            if (!validOperations.Contains(operation.ToLower()))
                return FileSystemError.InvalidOperation(operation);

            var projectRoot = Application.dataPath.Replace("/Assets", "");
            projectRoot = Path.GetFullPath(projectRoot);

            // Validate and resolve paths
            var pathValidation = ValidateAndResolvePaths(operation.ToLower(), sourcePath, destinationPath, newName, projectRoot);
            if (!pathValidation.IsValid)
                return pathValidation.ErrorMessage!;

            // Execute operation
            return operation.ToLower() switch
            {
                "copy" => PerformCopyOperation(pathValidation, overwrite, recursive, preserveAttributes, 
                    createBackup, backupPath, dryRun, refreshAssets),
                "move" => PerformMoveOperation(pathValidation, overwrite, recursive, preserveAttributes, 
                    createBackup, backupPath, dryRun, refreshAssets),
                "rename" => PerformRenameOperation(pathValidation, overwrite, preserveAttributes, 
                    createBackup, backupPath, dryRun, refreshAssets),
                "createdirectory" => PerformCreateDirectoryOperation(pathValidation, dryRun, refreshAssets),
                "deletedirectory" => PerformDeleteDirectoryOperation(pathValidation, recursive, 
                    createBackup, backupPath, dryRun, refreshAssets),
                _ => FileSystemError.InvalidOperation(operation)
            };
        }

        private PathValidationResult ValidateAndResolvePaths(string operation, string sourcePath, 
            string? destinationPath, string? newName, string projectRoot)
        {
            var result = new PathValidationResult();

            try
            {
                // Validate source path
                if (string.IsNullOrWhiteSpace(sourcePath))
                {
                    result.ErrorMessage = "Source path is required";
                    return result;
                }

                // Security validation
                if (sourcePath.Contains("..") || (destinationPath?.Contains("..") ?? false))
                {
                    result.ErrorMessage = "Path traversal detected - '..' not allowed in paths";
                    return result;
                }

                // Resolve source path
                sourcePath = sourcePath.Replace('\\', '/').Trim();
                var fullSourcePath = Path.IsPathRooted(sourcePath) ? sourcePath : Path.Combine(projectRoot, sourcePath);
                fullSourcePath = Path.GetFullPath(fullSourcePath);

                if (!fullSourcePath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                {
                    result.ErrorMessage = "Source path must be within the project directory";
                    return result;
                }

                result.SourcePath = sourcePath;
                result.FullSourcePath = fullSourcePath;

                // Validate operation-specific requirements
                switch (operation)
                {
                    case "copy":
                    case "move":
                        if (string.IsNullOrWhiteSpace(destinationPath))
                        {
                            result.ErrorMessage = $"{operation} operation requires destinationPath";
                            return result;
                        }
                        break;

                    case "rename":
                        if (string.IsNullOrWhiteSpace(newName))
                        {
                            result.ErrorMessage = "Rename operation requires newName";
                            return result;
                        }
                        break;

                    case "createdirectory":
                    case "deletedirectory":
                    case "getmetadata":
                    case "listcontents":
                        // Only source path needed
                        break;
                }

                // Resolve destination path if provided
                if (!string.IsNullOrWhiteSpace(destinationPath))
                {
                    destinationPath = destinationPath.Replace('\\', '/').Trim();
                    var fullDestinationPath = Path.IsPathRooted(destinationPath) ? destinationPath : Path.Combine(projectRoot, destinationPath);
                    fullDestinationPath = Path.GetFullPath(fullDestinationPath);

                    if (!fullDestinationPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        result.ErrorMessage = "Destination path must be within the project directory";
                        return result;
                    }

                    result.DestinationPath = destinationPath;
                    result.FullDestinationPath = fullDestinationPath;
                }

                // Handle rename operation
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    var sourceDir = Path.GetDirectoryName(fullSourcePath)!;
                    var fullNewPath = Path.Combine(sourceDir, newName);
                    result.FullDestinationPath = fullNewPath;
                    result.DestinationPath = Path.GetRelativePath(projectRoot, fullNewPath);
                }

                result.IsValid = true;
                return result;
            }
            catch (Exception ex)
            {
                result.ErrorMessage = $"Path validation failed: {ex.Message}";
                return result;
            }
        }

        private string PerformCopyOperation(PathValidationResult paths, bool overwrite, bool recursive, 
            bool preserveAttributes, bool createBackup, string backupPath, bool dryRun, bool refreshAssets)
        {
            var sourceExists = File.Exists(paths.FullSourcePath) || Directory.Exists(paths.FullSourcePath);
            if (!sourceExists)
                return FileSystemError.SourceNotFound(paths.SourcePath);

            var isDirectory = Directory.Exists(paths.FullSourcePath);
            var destinationExists = File.Exists(paths.FullDestinationPath!) || Directory.Exists(paths.FullDestinationPath!);

            if (destinationExists && !overwrite)
                return FileSystemError.DestinationExists(paths.DestinationPath!);

            var operationPlan = new FileSystemOperationPlan
            {
                Operation = "copy",
                IsDirectory = isDirectory,
                SourcePath = paths.SourcePath,
                DestinationPath = paths.DestinationPath!,
                Recursive = recursive
            };

            if (isDirectory)
            {
                operationPlan.Items = GetDirectoryOperationItems(paths.FullSourcePath, paths.FullDestinationPath!, recursive);
            }
            else
            {
                operationPlan.Items = new List<FileSystemOperationItem>
                {
                    new FileSystemOperationItem
                    {
                        SourcePath = paths.FullSourcePath,
                        DestinationPath = paths.FullDestinationPath!,
                        IsDirectory = false,
                        Size = new FileInfo(paths.FullSourcePath).Length
                    }
                };
            }

            if (dryRun)
                return FormatDryRunResult(operationPlan);

            // Create backup if requested
            if (createBackup && destinationExists)
            {
                var backupResult = CreateFileSystemBackup(paths.FullDestinationPath!, backupPath, Application.dataPath.Replace("/Assets", ""));
                if (!backupResult.Success)
                    return backupResult.ErrorMessage!;
            }

            // Perform copy operation
            var copyResult = ExecuteCopyOperation(operationPlan, preserveAttributes);
            
            if (refreshAssets && (IsUnityAsset(paths.SourcePath) || IsUnityAsset(paths.DestinationPath!)))
            {
                AssetDatabase.Refresh();
            }

            return FormatOperationResult(copyResult, operationPlan);
        }

        private string PerformMoveOperation(PathValidationResult paths, bool overwrite, bool recursive, 
            bool preserveAttributes, bool createBackup, string backupPath, bool dryRun, bool refreshAssets)
        {
            var sourceExists = File.Exists(paths.FullSourcePath) || Directory.Exists(paths.FullSourcePath);
            if (!sourceExists)
                return FileSystemError.SourceNotFound(paths.SourcePath);

            var isDirectory = Directory.Exists(paths.FullSourcePath);
            var destinationExists = File.Exists(paths.FullDestinationPath!) || Directory.Exists(paths.FullDestinationPath!);

            if (destinationExists && !overwrite)
                return FileSystemError.DestinationExists(paths.DestinationPath!);

            var operationPlan = new FileSystemOperationPlan
            {
                Operation = "move",
                IsDirectory = isDirectory,
                SourcePath = paths.SourcePath,
                DestinationPath = paths.DestinationPath!,
                Recursive = recursive
            };

            if (isDirectory)
            {
                operationPlan.Items = GetDirectoryOperationItems(paths.FullSourcePath, paths.FullDestinationPath!, recursive);
            }
            else
            {
                operationPlan.Items = new List<FileSystemOperationItem>
                {
                    new FileSystemOperationItem
                    {
                        SourcePath = paths.FullSourcePath,
                        DestinationPath = paths.FullDestinationPath!,
                        IsDirectory = false,
                        Size = new FileInfo(paths.FullSourcePath).Length
                    }
                };
            }

            if (dryRun)
                return FormatDryRunResult(operationPlan);

            // Create backup if requested
            if (createBackup)
            {
                var backupResult = CreateFileSystemBackup(paths.FullSourcePath, backupPath, Application.dataPath.Replace("/Assets", ""));
                if (!backupResult.Success)
                    return backupResult.ErrorMessage!;
            }

            // Perform move operation
            var moveResult = ExecuteMoveOperation(operationPlan, preserveAttributes);
            
            if (refreshAssets && (IsUnityAsset(paths.SourcePath) || IsUnityAsset(paths.DestinationPath!)))
            {
                AssetDatabase.Refresh();
            }

            return FormatOperationResult(moveResult, operationPlan);
        }

        private string PerformRenameOperation(PathValidationResult paths, bool overwrite, bool preserveAttributes, 
            bool createBackup, string backupPath, bool dryRun, bool refreshAssets)
        {
            var sourceExists = File.Exists(paths.FullSourcePath) || Directory.Exists(paths.FullSourcePath);
            if (!sourceExists)
                return FileSystemError.SourceNotFound(paths.SourcePath);

            var destinationExists = File.Exists(paths.FullDestinationPath!) || Directory.Exists(paths.FullDestinationPath!);
            if (destinationExists && !overwrite)
                return FileSystemError.DestinationExists(paths.DestinationPath!);

            var isDirectory = Directory.Exists(paths.FullSourcePath);
            
            var operationPlan = new FileSystemOperationPlan
            {
                Operation = "rename",
                IsDirectory = isDirectory,
                SourcePath = paths.SourcePath,
                DestinationPath = paths.DestinationPath!,
                Items = new List<FileSystemOperationItem>
                {
                    new FileSystemOperationItem
                    {
                        SourcePath = paths.FullSourcePath,
                        DestinationPath = paths.FullDestinationPath!,
                        IsDirectory = isDirectory,
                        Size = isDirectory ? 0 : new FileInfo(paths.FullSourcePath).Length
                    }
                }
            };

            if (dryRun)
                return FormatDryRunResult(operationPlan);

            // Create backup if requested
            if (createBackup)
            {
                var backupResult = CreateFileSystemBackup(paths.FullSourcePath, backupPath, Application.dataPath.Replace("/Assets", ""));
                if (!backupResult.Success)
                    return backupResult.ErrorMessage!;
            }

            // Perform rename operation
            var renameResult = ExecuteRenameOperation(operationPlan, preserveAttributes);
            
            if (refreshAssets && IsUnityAsset(paths.SourcePath))
            {
                AssetDatabase.Refresh();
            }

            return FormatOperationResult(renameResult, operationPlan);
        }

        private string PerformCreateDirectoryOperation(PathValidationResult paths, bool dryRun, bool refreshAssets)
        {
            if (Directory.Exists(paths.FullSourcePath))
                return FileSystemError.DirectoryAlreadyExists(paths.SourcePath);

            var operationPlan = new FileSystemOperationPlan
            {
                Operation = "createDirectory",
                IsDirectory = true,
                SourcePath = paths.SourcePath,
                Items = new List<FileSystemOperationItem>
                {
                    new FileSystemOperationItem
                    {
                        DestinationPath = paths.FullSourcePath,
                        IsDirectory = true
                    }
                }
            };

            if (dryRun)
                return FormatDryRunResult(operationPlan);

            try
            {
                Directory.CreateDirectory(paths.FullSourcePath);
                
                if (refreshAssets && IsUnityAsset(paths.SourcePath))
                {
                    AssetDatabase.Refresh();
                }

                var result = new FileSystemOperationResult
                {
                    Success = true,
                    ItemsProcessed = 1,
                    SuccessfulItems = 1
                };

                return FormatOperationResult(result, operationPlan);
            }
            catch (Exception ex)
            {
                return FileSystemError.DirectoryCreationFailed(paths.SourcePath, ex.Message);
            }
        }

        private string PerformDeleteDirectoryOperation(PathValidationResult paths, bool recursive, 
            bool createBackup, string backupPath, bool dryRun, bool refreshAssets)
        {
            if (!Directory.Exists(paths.FullSourcePath))
                return FileSystemError.DirectoryNotFound(paths.SourcePath);

            var items = GetDirectoryOperationItems(paths.FullSourcePath, "", recursive);
            
            var operationPlan = new FileSystemOperationPlan
            {
                Operation = "deleteDirectory",
                IsDirectory = true,
                SourcePath = paths.SourcePath,
                Recursive = recursive,
                Items = items
            };

            if (dryRun)
                return FormatDryRunResult(operationPlan);

            // Create backup if requested
            if (createBackup)
            {
                var backupResult = CreateFileSystemBackup(paths.FullSourcePath, backupPath, Application.dataPath.Replace("/Assets", ""));
                if (!backupResult.Success)
                    return backupResult.ErrorMessage!;
            }

            try
            {
                Directory.Delete(paths.FullSourcePath, recursive);
                
                if (refreshAssets && IsUnityAsset(paths.SourcePath))
                {
                    AssetDatabase.Refresh();
                }

                var result = new FileSystemOperationResult
                {
                    Success = true,
                    ItemsProcessed = items.Count,
                    SuccessfulItems = items.Count
                };

                return FormatOperationResult(result, operationPlan);
            }
            catch (Exception ex)
            {
                return FileSystemError.DirectoryDeletionFailed(paths.SourcePath, ex.Message);
            }
        }

        // Helper methods for operations
        private List<FileSystemOperationItem> GetDirectoryOperationItems(string sourcePath, string destinationPath, bool recursive)
        {
            var items = new List<FileSystemOperationItem>();
            
            if (!Directory.Exists(sourcePath))
                return items;

            var dirInfo = new DirectoryInfo(sourcePath);
            
            // Add files
            foreach (var file in dirInfo.GetFiles())
            {
                var destPath = string.IsNullOrEmpty(destinationPath) ? "" : 
                    Path.Combine(destinationPath, Path.GetRelativePath(sourcePath, file.FullName));
                
                items.Add(new FileSystemOperationItem
                {
                    SourcePath = file.FullName,
                    DestinationPath = destPath,
                    IsDirectory = false,
                    Size = file.Length
                });
            }

            // Add subdirectories if recursive
            if (recursive)
            {
                foreach (var subDir in dirInfo.GetDirectories())
                {
                    var destPath = string.IsNullOrEmpty(destinationPath) ? "" :
                        Path.Combine(destinationPath, Path.GetRelativePath(sourcePath, subDir.FullName));
                    
                    items.Add(new FileSystemOperationItem
                    {
                        SourcePath = subDir.FullName,
                        DestinationPath = destPath,
                        IsDirectory = true
                    });

                    items.AddRange(GetDirectoryOperationItems(subDir.FullName, destPath, recursive));
                }
            }

            return items;
        }

        private FileSystemOperationResult ExecuteCopyOperation(FileSystemOperationPlan plan, bool preserveAttributes)
        {
            var result = new FileSystemOperationResult();
            var errors = new List<string>();

            try
            {
                foreach (var item in plan.Items)
                {
                    try
                    {
                        if (item.IsDirectory)
                        {
                            if (!Directory.Exists(item.DestinationPath))
                            {
                                Directory.CreateDirectory(item.DestinationPath);
                            }
                        }
                        else
                        {
                            var destDir = Path.GetDirectoryName(item.DestinationPath);
                            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                            {
                                Directory.CreateDirectory(destDir);
                            }

                            File.Copy(item.SourcePath, item.DestinationPath, true);

                            if (preserveAttributes)
                            {
                                var sourceInfo = new FileInfo(item.SourcePath);
                                var destInfo = new FileInfo(item.DestinationPath);
                                destInfo.CreationTime = sourceInfo.CreationTime;
                                destInfo.LastWriteTime = sourceInfo.LastWriteTime;
                                destInfo.LastAccessTime = sourceInfo.LastAccessTime;
                                destInfo.Attributes = sourceInfo.Attributes;
                            }
                        }

                        result.SuccessfulItems++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Failed to copy '{item.SourcePath}': {ex.Message}");
                        result.FailedItems++;
                    }

                    result.ItemsProcessed++;
                }

                result.Success = result.FailedItems == 0;
                result.Errors = errors;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Errors = new List<string> { $"Copy operation failed: {ex.Message}" };
                return result;
            }
        }

        private FileSystemOperationResult ExecuteMoveOperation(FileSystemOperationPlan plan, bool preserveAttributes)
        {
            var result = new FileSystemOperationResult();
            var errors = new List<string>();

            try
            {
                foreach (var item in plan.Items)
                {
                    try
                    {
                        if (item.IsDirectory)
                        {
                            Directory.Move(item.SourcePath, item.DestinationPath);
                        }
                        else
                        {
                            var destDir = Path.GetDirectoryName(item.DestinationPath);
                            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                            {
                                Directory.CreateDirectory(destDir);
                            }

                            if (File.Exists(item.DestinationPath))
                            {
                                File.Delete(item.DestinationPath);
                            }
                            File.Move(item.SourcePath, item.DestinationPath);
                        }

                        result.SuccessfulItems++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Failed to move '{item.SourcePath}': {ex.Message}");
                        result.FailedItems++;
                    }

                    result.ItemsProcessed++;
                }

                result.Success = result.FailedItems == 0;
                result.Errors = errors;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Errors = new List<string> { $"Move operation failed: {ex.Message}" };
                return result;
            }
        }

        private FileSystemOperationResult ExecuteRenameOperation(FileSystemOperationPlan plan, bool preserveAttributes)
        {
            var result = new FileSystemOperationResult();
            
            try
            {
                var item = plan.Items[0];
                
                if (item.IsDirectory)
                {
                    Directory.Move(item.SourcePath, item.DestinationPath);
                }
                else
                {
                    if (File.Exists(item.DestinationPath))
                    {
                        File.Delete(item.DestinationPath);
                    }
                    File.Move(item.SourcePath, item.DestinationPath);
                }

                result.Success = true;
                result.ItemsProcessed = 1;
                result.SuccessfulItems = 1;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Errors = new List<string> { $"Rename operation failed: {ex.Message}" };
                return result;
            }
        }

        private BackupResult CreateFileSystemBackup(string sourcePath, string backupPath, string projectRoot)
        {
            var result = new BackupResult();
            
            try
            {
                var fullBackupPath = Path.Combine(projectRoot, backupPath);
                var timestampFolder = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var sessionBackupPath = Path.Combine(fullBackupPath, timestampFolder);

                if (!Directory.Exists(sessionBackupPath))
                {
                    Directory.CreateDirectory(sessionBackupPath);
                }

                var relativePath = Path.GetRelativePath(projectRoot, sourcePath);
                var backupFilePath = Path.Combine(sessionBackupPath, relativePath);
                
                var backupDir = Path.GetDirectoryName(backupFilePath);
                if (!string.IsNullOrEmpty(backupDir) && !Directory.Exists(backupDir))
                {
                    Directory.CreateDirectory(backupDir);
                }

                if (Directory.Exists(sourcePath))
                {
                    CopyDirectory(sourcePath, backupFilePath, true);
                }
                else
                {
                    File.Copy(sourcePath, backupFilePath, true);
                }

                result.Success = true;
                result.Operations = new List<BackupOperation>
                {
                    new BackupOperation
                    {
                        OriginalPath = sourcePath,
                        BackupPath = backupFilePath,
                        Success = true
                    }
                };

                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"Backup creation failed: {ex.Message}";
                return result;
            }
        }

        private void CopyDirectory(string sourcePath, string destinationPath, bool recursive)
        {
            var dir = new DirectoryInfo(sourcePath);
            if (!dir.Exists)
                throw new DirectoryNotFoundException($"Source directory not found: {sourcePath}");

            Directory.CreateDirectory(destinationPath);

            foreach (FileInfo file in dir.GetFiles())
            {
                string targetFilePath = Path.Combine(destinationPath, file.Name);
                file.CopyTo(targetFilePath);
            }

            if (recursive)
            {
                foreach (DirectoryInfo subDir in dir.GetDirectories())
                {
                    string newDestinationPath = Path.Combine(destinationPath, subDir.Name);
                    CopyDirectory(subDir.FullName, newDestinationPath, true);
                }
            }
        }

        private (long size, int fileCount, int dirCount) CalculateDirectoryStats(string directoryPath)
        {
            long totalSize = 0;
            int fileCount = 0;
            int dirCount = 0;

            try
            {
                var dirInfo = new DirectoryInfo(directoryPath);
                
                foreach (var file in dirInfo.GetFiles())
                {
                    totalSize += file.Length;
                    fileCount++;
                }

                foreach (var subDir in dirInfo.GetDirectories())
                {
                    dirCount++;
                    var (subSize, subFiles, subDirs) = CalculateDirectoryStats(subDir.FullName);
                    totalSize += subSize;
                    fileCount += subFiles;
                    dirCount += subDirs;
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip directories we can't access
            }

            return (totalSize, fileCount, dirCount);
        }

        private string FormatDryRunResult(FileSystemOperationPlan plan)
        {
            var preview = new
            {
                DryRun = true,
                Operation = plan.Operation,
                Source = plan.SourcePath,
                Destination = plan.DestinationPath,
                IsDirectory = plan.IsDirectory,
                Recursive = plan.Recursive,
                Summary = new
                {
                    TotalItems = plan.Items.Count,
                    Files = plan.Items.Count(i => !i.IsDirectory),
                    Directories = plan.Items.Count(i => i.IsDirectory),
                    TotalSize = plan.Items.Where(i => !i.IsDirectory).Sum(i => i.Size)
                },
                Items = plan.Items.Take(10).Select(i => new
                {
                    Source = Path.GetRelativePath(Application.dataPath.Replace("/Assets", ""), i.SourcePath).Replace('\\', '/'),
                    Destination = string.IsNullOrEmpty(i.DestinationPath) ? null : 
                        Path.GetRelativePath(Application.dataPath.Replace("/Assets", ""), i.DestinationPath).Replace('\\', '/'),
                    IsDirectory = i.IsDirectory,
                    Size = i.Size
                }).ToList(),
                ShowingFirst = Math.Min(10, plan.Items.Count)
            };

            var json = JsonSerializer.Serialize(preview, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Dry Run] Preview of {plan.Operation} operation:\n\n{json}";
        }

        private string FormatOperationResult(FileSystemOperationResult result, FileSystemOperationPlan plan)
        {
            var output = new
            {
                Success = result.Success,
                Operation = plan.Operation,
                Source = plan.SourcePath,
                Destination = plan.DestinationPath,
                Summary = new
                {
                    ItemsProcessed = result.ItemsProcessed,
                    SuccessfulItems = result.SuccessfulItems,
                    FailedItems = result.FailedItems,
                    TotalSize = plan.Items.Where(i => !i.IsDirectory).Sum(i => i.Size)
                },
                Errors = result.Errors
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            var status = result.Success ? "Success" : "Partial Success";
            var message = result.Success 
                ? $"{plan.Operation} operation completed successfully"
                : $"{plan.Operation} operation completed with {result.FailedItems} error(s)";

            return $"[{status}] {message}\n\n{json}";
        }

        // Data structures for file system operations
        public class PathValidationResult
        {
            public bool IsValid { get; set; }
            public string? ErrorMessage { get; set; }
            public string SourcePath { get; set; } = "";
            public string? DestinationPath { get; set; }
            public string FullSourcePath { get; set; } = "";
            public string? FullDestinationPath { get; set; }
        }

        public class FileSystemOperationPlan
        {
            public string Operation { get; set; } = "";
            public string SourcePath { get; set; } = "";
            public string? DestinationPath { get; set; }
            public bool IsDirectory { get; set; }
            public bool Recursive { get; set; }
            public List<FileSystemOperationItem> Items { get; set; } = new();
        }

        public class FileSystemOperationItem
        {
            public string SourcePath { get; set; } = "";
            public string DestinationPath { get; set; } = "";
            public bool IsDirectory { get; set; }
            public long Size { get; set; }
        }

        public class FileSystemOperationResult
        {
            public bool Success { get; set; }
            public int ItemsProcessed { get; set; }
            public int SuccessfulItems { get; set; }
            public int FailedItems { get; set; }
            public List<string> Errors { get; set; } = new();
        }

        public class FileSystemMetadata
        {
            public string Path { get; set; } = "";
            public string FullPath { get; set; } = "";
            public string Name { get; set; } = "";
            public bool Exists { get; set; }
            public bool IsDirectory { get; set; }
            public bool IsUnityAsset { get; set; }
            public long Size { get; set; }
            public string? Extension { get; set; }
            public DateTime CreationTime { get; set; }
            public DateTime LastWriteTime { get; set; }
            public DateTime LastAccessTime { get; set; }
            public string? Attributes { get; set; }
            public bool IsReadOnly { get; set; }
            public int FileCount { get; set; }
            public int DirectoryCount { get; set; }
        }

        public static class FileSystemError
        {
            public static string InvalidOperation(string operation)
                => $"[Error] Invalid file system operation '{operation}'. Valid operations: copy, move, rename, createDirectory, deleteDirectory";

            public static string SourceNotFound(string path)
                => $"[Error] Source path '{path}' does not exist.";

            public static string DestinationExists(string path)
                => $"[Error] Destination '{path}' already exists. Use overwrite=true to replace.";

            public static string DirectoryNotFound(string path)
                => $"[Error] Directory '{path}' does not exist.";

            public static string DirectoryAlreadyExists(string path)
                => $"[Error] Directory '{path}' already exists.";

            public static string DirectoryCreationFailed(string path, string reason)
                => $"[Error] Failed to create directory '{path}': {reason}";

            public static string DirectoryDeletionFailed(string path, string reason)
                => $"[Error] Failed to delete directory '{path}': {reason}";
        }
    }

    // Extension method for pattern matching
    public static class StringExtensions
    {
        public static bool MatchesPattern(this string input, string pattern)
        {
            if (string.IsNullOrEmpty(pattern) || pattern == "*")
                return true;

            // Simple wildcard matching - convert to regex
            var regexPattern = "^" + System.Text.RegularExpressions.Regex.Escape(pattern)
                .Replace("\\*", ".*")
                .Replace("\\?", ".") + "$";
            
            return System.Text.RegularExpressions.Regex.IsMatch(input, regexPattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
    }
}
