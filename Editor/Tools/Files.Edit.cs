#pragma warning disable CS8632
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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
            "Files_Edit",
            Title = "Edit Files"
        )]
        [Description(@"Edit and modify existing files with granular control and comprehensive safety features.
- Find and replace operations with text or regex patterns
- Line-based operations: insert, delete, modify specific lines
- Content operations: append, prepend, insert at positions
- Section replacement: replace content between line ranges
- Batch operations: multiple edits in a single operation
- Backup functionality and dry run mode for safety
- Unity integration with asset database handling")]
        public string EditFiles
        (
            [Description("File path to edit (relative to project root). Example: 'Assets/Scripts/PlayerController.cs'")]
            string filePath,
            [Description("Edit operations to perform. JSON array of operations with type, parameters, etc.")]
            EditOperation[] operations,
            [Description("Whether to create backup before editing (default: true)")]
            bool createBackup = true,
            [Description("Backup directory path (default: 'Backups/EditedFiles')")]
            string backupPath = "Backups/EditedFiles",
            [Description("Dry run mode - show what would be changed without actually editing (default: false)")]
            bool dryRun = false,
            [Description("Text encoding for the file. Options: 'utf8', 'utf8-bom', 'ascii' (default: 'utf8')")]
            string encoding = "utf8",
            [Description("Line ending style. Options: 'lf', 'crlf', 'auto' (default: 'auto')")]
            string lineEndings = "auto",
            [Description("Automatically refresh AssetDatabase after editing (default: true)")]
            bool refreshAssets = true,
            [Description("Maximum file size in MB to edit (default: 50MB)")]
            int maxFileSizeMB = 50
        )
        {
            return MainThread.Instance.Run(() =>
            {
                try
                {
                    return EditFilesInternal(filePath, operations, createBackup, backupPath, 
                        dryRun, encoding, lineEndings, refreshAssets, maxFileSizeMB);
                }
                catch (Exception ex)
                {
                    return $"[Error] File editing failed: {ex.Message}";
                }
            });
        }

        private string EditFilesInternal(string filePath, EditOperation[] operations, bool createBackup, 
            string backupPath, bool dryRun, string encoding, string lineEndings, bool refreshAssets, int maxFileSizeMB)
        {
            // Validate inputs
            if (string.IsNullOrWhiteSpace(filePath))
                return EditError.EmptyFilePath();

            if (operations == null || operations.Length == 0)
                return EditError.NoOperationsSpecified();

            var projectRoot = Application.dataPath.Replace("/Assets", "");
            projectRoot = Path.GetFullPath(projectRoot);
            var maxSize = maxFileSizeMB * 1024 * 1024;

            // Validate file and operations
            var validation = ValidateFileForEditing(filePath, projectRoot, maxSize);
            if (!validation.IsValid)
                return validation.Error!;

            var operationValidation = ValidateOperations(operations);
            if (!operationValidation.IsValid)
                return operationValidation.ErrorMessage!;

            // Read current file content
            var currentContent = File.ReadAllText(validation.FullPath);
            var currentLines = currentContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

            // Create backup if requested
            if (createBackup && !dryRun)
            {
                var backupResult = CreateEditBackup(validation.FullPath, backupPath, projectRoot);
                if (!backupResult.Success)
                    return backupResult.ErrorMessage!;
            }

            // Process operations
            var editResult = ProcessEditOperations(currentLines, operations, dryRun);
            
            if (!editResult.Success)
                return editResult.ErrorMessage!;

            // Dry run mode - return preview
            if (dryRun)
            {
                return FormatDryRunResult(validation, editResult, currentContent);
            }

            // Apply changes to file
            var newContent = string.Join(GetLineEnding(lineEndings), editResult.ModifiedLines);
            
            try
            {
                var fileEncoding = GetEncoding(encoding);
                File.WriteAllText(validation.FullPath, newContent, fileEncoding);

                if (refreshAssets && IsUnityAsset(filePath))
                {
                    AssetDatabase.Refresh();
                }

                return FormatEditResult(validation, editResult, currentContent, newContent, createBackup);
            }
            catch (Exception ex)
            {
                return EditError.FileWriteFailed(filePath, ex.Message);
            }
        }

        private FileEditValidation ValidateFileForEditing(string filePath, string projectRoot, long maxSize)
        {
            var result = new FileEditValidation { FilePath = filePath };

            try
            {
                // Basic validation
                filePath = filePath.Replace('\\', '/').Trim();

                if (filePath.Contains(".."))
                {
                    result.Error = "Path traversal detected - '..' not allowed in file paths";
                    return result;
                }

                var fullPath = Path.IsPathRooted(filePath) ? filePath : Path.Combine(projectRoot, filePath);
                fullPath = Path.GetFullPath(fullPath);

                if (!fullPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                {
                    result.Error = "File path must be within the project directory";
                    return result;
                }

                if (!File.Exists(fullPath))
                {
                    result.Error = "File does not exist";
                    return result;
                }

                var fileInfo = new FileInfo(fullPath);
                if (fileInfo.Length > maxSize)
                {
                    result.Error = $"File too large ({fileInfo.Length / (1024 * 1024)}MB) - increase maxFileSizeMB limit";
                    return result;
                }

                result.FullPath = fullPath;
                result.FileInfo = fileInfo;
                result.IsUnityAsset = IsUnityAsset(filePath);
                result.IsValid = true;
                
                return result;
            }
            catch (Exception ex)
            {
                result.Error = $"File validation failed: {ex.Message}";
                return result;
            }
        }

        private OperationValidation ValidateOperations(EditOperation[] operations)
        {
            var result = new OperationValidation();
            var errors = new List<string>();

            for (int i = 0; i < operations.Length; i++)
            {
                var op = operations[i];
                var opErrors = ValidateSingleOperation(op, i);
                errors.AddRange(opErrors);
            }

            if (errors.Any())
            {
                result.IsValid = false;
                result.ErrorMessage = "Operation validation failed:\n" + string.Join("\n", errors);
            }
            else
            {
                result.IsValid = true;
            }

            return result;
        }

        private List<string> ValidateSingleOperation(EditOperation operation, int index)
        {
            var errors = new List<string>();
            var prefix = $"Operation {index + 1}:";

            if (string.IsNullOrEmpty(operation.Type))
            {
                errors.Add($"{prefix} Operation type is required");
                return errors;
            }

            switch (operation.Type.ToLower())
            {
                case "findreplace":
                    if (string.IsNullOrEmpty(operation.FindText))
                        errors.Add($"{prefix} FindText is required for findReplace operation");
                    if (operation.ReplaceText == null)
                        errors.Add($"{prefix} ReplaceText is required for findReplace operation");
                    break;

                case "insertline":
                    if (operation.LineNumber < 1)
                        errors.Add($"{prefix} LineNumber must be >= 1 for insertLine operation");
                    if (string.IsNullOrEmpty(operation.Content))
                        errors.Add($"{prefix} Content is required for insertLine operation");
                    break;

                case "deleteline":
                    if (operation.LineNumber < 1)
                        errors.Add($"{prefix} LineNumber must be >= 1 for deleteLine operation");
                    break;

                case "modifyline":
                    if (operation.LineNumber < 1)
                        errors.Add($"{prefix} LineNumber must be >= 1 for modifyLine operation");
                    if (string.IsNullOrEmpty(operation.Content))
                        errors.Add($"{prefix} Content is required for modifyLine operation");
                    break;

                case "append":
                case "prepend":
                    if (string.IsNullOrEmpty(operation.Content))
                        errors.Add($"{prefix} Content is required for {operation.Type} operation");
                    break;

                case "insertatposition":
                    if (operation.Position < 0)
                        errors.Add($"{prefix} Position must be >= 0 for insertAtPosition operation");
                    if (string.IsNullOrEmpty(operation.Content))
                        errors.Add($"{prefix} Content is required for insertAtPosition operation");
                    break;

                case "replacesection":
                    if (operation.StartLine < 1)
                        errors.Add($"{prefix} StartLine must be >= 1 for replaceSection operation");
                    if (operation.EndLine < operation.StartLine)
                        errors.Add($"{prefix} EndLine must be >= StartLine for replaceSection operation");
                    if (operation.Content == null)
                        errors.Add($"{prefix} Content is required for replaceSection operation");
                    break;

                default:
                    errors.Add($"{prefix} Unknown operation type '{operation.Type}'. Valid types: findReplace, insertLine, deleteLine, modifyLine, append, prepend, insertAtPosition, replaceSection");
                    break;
            }

            return errors;
        }

        private EditOperationResult ProcessEditOperations(string[] originalLines, EditOperation[] operations, bool dryRun)
        {
            var result = new EditOperationResult();
            var workingLines = originalLines.ToList();
            var appliedOperations = new List<AppliedOperation>();

            try
            {
                foreach (var operation in operations)
                {
                    var applied = ApplyOperation(workingLines, operation, originalLines.Length);
                    appliedOperations.Add(applied);

                    if (!applied.Success)
                    {
                        result.Success = false;
                        result.ErrorMessage = applied.ErrorMessage;
                        return result;
                    }
                }

                result.Success = true;
                result.ModifiedLines = workingLines.ToArray();
                result.AppliedOperations = appliedOperations;
                result.OriginalLineCount = originalLines.Length;
                result.ModifiedLineCount = workingLines.Count;

                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.ErrorMessage = $"Operation processing failed: {ex.Message}";
                return result;
            }
        }

        private AppliedOperation ApplyOperation(List<string> lines, EditOperation operation, int originalLineCount)
        {
            var applied = new AppliedOperation 
            { 
                Operation = operation,
                OriginalLineCount = lines.Count
            };

            try
            {
                switch (operation.Type.ToLower())
                {
                    case "findreplace":
                        ApplyFindReplace(lines, operation, applied);
                        break;

                    case "insertline":
                        ApplyInsertLine(lines, operation, applied);
                        break;

                    case "deleteline":
                        ApplyDeleteLine(lines, operation, applied);
                        break;

                    case "modifyline":
                        ApplyModifyLine(lines, operation, applied);
                        break;

                    case "append":
                        ApplyAppend(lines, operation, applied);
                        break;

                    case "prepend":
                        ApplyPrepend(lines, operation, applied);
                        break;

                    case "insertatposition":
                        ApplyInsertAtPosition(lines, operation, applied);
                        break;

                    case "replacesection":
                        ApplyReplaceSection(lines, operation, applied);
                        break;

                    default:
                        applied.Success = false;
                        applied.ErrorMessage = $"Unknown operation type: {operation.Type}";
                        return applied;
                }

                applied.Success = true;
                applied.ModifiedLineCount = lines.Count;
                return applied;
            }
            catch (Exception ex)
            {
                applied.Success = false;
                applied.ErrorMessage = $"Operation '{operation.Type}' failed: {ex.Message}";
                return applied;
            }
        }

        private void ApplyFindReplace(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            var matchCount = 0;
            var modifiedLines = new List<int>();

            if (operation.UseRegex)
            {
                var regexOptions = RegexOptions.None;
                if (operation.IgnoreCase) regexOptions |= RegexOptions.IgnoreCase;
                var regex = new Regex(operation.FindText!, regexOptions);

                for (int i = 0; i < lines.Count; i++)
                {
                    var originalLine = lines[i];
                    var newLine = regex.Replace(originalLine, operation.ReplaceText!);
                    if (newLine != originalLine)
                    {
                        lines[i] = newLine;
                        matchCount++;
                        modifiedLines.Add(i + 1);
                    }
                }
            }
            else
            {
                var comparison = operation.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                
                for (int i = 0; i < lines.Count; i++)
                {
                    var originalLine = lines[i];
                    if (originalLine.Contains(operation.FindText!, comparison))
                    {
                        lines[i] = originalLine.Replace(operation.FindText!, operation.ReplaceText!, comparison);
                        matchCount++;
                        modifiedLines.Add(i + 1);
                    }
                }
            }

            applied.MatchCount = matchCount;
            applied.ModifiedLineNumbers = modifiedLines;
            applied.Details = $"Replaced {matchCount} occurrence(s) on lines: {string.Join(", ", modifiedLines)}";
        }

        private void ApplyInsertLine(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            var insertIndex = operation.LineNumber - 1; // Convert to 0-based
            if (insertIndex < 0) insertIndex = 0;
            if (insertIndex > lines.Count) insertIndex = lines.Count;

            lines.Insert(insertIndex, operation.Content!);
            applied.Details = $"Inserted line at position {operation.LineNumber}";
        }

        private void ApplyDeleteLine(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            var deleteIndex = operation.LineNumber - 1; // Convert to 0-based
            if (deleteIndex < 0 || deleteIndex >= lines.Count)
            {
                throw new ArgumentException($"Line number {operation.LineNumber} is out of range (1-{lines.Count})");
            }

            var deletedContent = lines[deleteIndex];
            lines.RemoveAt(deleteIndex);
            applied.Details = $"Deleted line {operation.LineNumber}: '{deletedContent}'";
        }

        private void ApplyModifyLine(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            var modifyIndex = operation.LineNumber - 1; // Convert to 0-based
            if (modifyIndex < 0 || modifyIndex >= lines.Count)
            {
                throw new ArgumentException($"Line number {operation.LineNumber} is out of range (1-{lines.Count})");
            }

            var originalContent = lines[modifyIndex];
            lines[modifyIndex] = operation.Content!;
            applied.Details = $"Modified line {operation.LineNumber}: '{originalContent}' → '{operation.Content}'";
        }

        private void ApplyAppend(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            lines.Add(operation.Content!);
            applied.Details = $"Appended content at end of file (new line {lines.Count})";
        }

        private void ApplyPrepend(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            lines.Insert(0, operation.Content!);
            applied.Details = "Prepended content at beginning of file";
        }

        private void ApplyInsertAtPosition(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            var content = string.Join("", lines);
            var position = Math.Min(operation.Position, content.Length);
            
            var newContent = content.Insert(position, operation.Content!);
            var newLines = newContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None).ToList();
            
            lines.Clear();
            lines.AddRange(newLines);
            applied.Details = $"Inserted content at character position {position}";
        }

        private void ApplyReplaceSection(List<string> lines, EditOperation operation, AppliedOperation applied)
        {
            var startIndex = operation.StartLine - 1; // Convert to 0-based
            var endIndex = operation.EndLine - 1;

            if (startIndex < 0 || startIndex >= lines.Count)
                throw new ArgumentException($"StartLine {operation.StartLine} is out of range (1-{lines.Count})");
            
            if (endIndex < 0 || endIndex >= lines.Count)
                throw new ArgumentException($"EndLine {operation.EndLine} is out of range (1-{lines.Count})");

            var linesToRemove = endIndex - startIndex + 1;
            var newLines = operation.Content!.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

            // Remove old lines
            for (int i = 0; i < linesToRemove; i++)
            {
                lines.RemoveAt(startIndex);
            }

            // Insert new lines
            for (int i = 0; i < newLines.Length; i++)
            {
                lines.Insert(startIndex + i, newLines[i]);
            }

            applied.Details = $"Replaced lines {operation.StartLine}-{operation.EndLine} ({linesToRemove} lines) with {newLines.Length} new lines";
        }

        private BackupResult CreateEditBackup(string filePath, string backupPath, string projectRoot)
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

                var relativePath = Path.GetRelativePath(projectRoot, filePath);
                var backupFilePath = Path.Combine(sessionBackupPath, relativePath);
                
                var backupDir = Path.GetDirectoryName(backupFilePath);
                if (!string.IsNullOrEmpty(backupDir) && !Directory.Exists(backupDir))
                {
                    Directory.CreateDirectory(backupDir);
                }

                File.Copy(filePath, backupFilePath, true);

                result.Success = true;
                result.Operations = new List<BackupOperation>
                {
                    new BackupOperation
                    {
                        OriginalPath = filePath,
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

        private string GetLineEnding(string lineEndings)
        {
            return lineEndings.ToLower() switch
            {
                "lf" => "\n",
                "crlf" => "\r\n",
                "auto" or _ => Environment.NewLine
            };
        }

        private string FormatDryRunResult(FileEditValidation validation, EditOperationResult editResult, string originalContent)
        {
            var preview = new
            {
                DryRun = true,
                File = new
                {
                    Path = validation.FilePath,
                    Size = validation.FileInfo?.Length ?? 0,
                    IsUnityAsset = validation.IsUnityAsset
                },
                Changes = new
                {
                    OriginalLineCount = editResult.OriginalLineCount,
                    ModifiedLineCount = editResult.ModifiedLineCount,
                    LinesAdded = editResult.ModifiedLineCount - editResult.OriginalLineCount,
                    OperationsApplied = editResult.AppliedOperations.Count
                },
                Operations = editResult.AppliedOperations.Select(op => new
                {
                    Type = op.Operation.Type,
                    Success = op.Success,
                    Details = op.Details,
                    MatchCount = op.MatchCount,
                    ModifiedLines = op.ModifiedLineNumbers
                }).ToList(),
                Preview = new
                {
                    OriginalLines = originalContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None).Take(10).ToArray(),
                    ModifiedLines = editResult.ModifiedLines.Take(10).ToArray(),
                    ShowingFirstLines = 10
                }
            };

            var json = JsonSerializer.Serialize(preview, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Dry Run] Preview of file editing operations:\n\n{json}";
        }

        private string FormatEditResult(FileEditValidation validation, EditOperationResult editResult, 
            string originalContent, string newContent, bool createBackup)
        {
            var originalLineCount = originalContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None).Length;
            var newLineCount = newContent.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None).Length;

            var result = new
            {
                Success = true,
                File = new
                {
                    Path = validation.FilePath,
                    OriginalSize = originalContent.Length,
                    NewSize = newContent.Length,
                    IsUnityAsset = validation.IsUnityAsset
                },
                Changes = new
                {
                    OriginalLineCount = originalLineCount,
                    NewLineCount = newLineCount,
                    LinesAdded = newLineCount - originalLineCount,
                    OperationsApplied = editResult.AppliedOperations.Count,
                    BackupCreated = createBackup
                },
                Operations = editResult.AppliedOperations.Select(op => new
                {
                    Type = op.Operation.Type,
                    Success = op.Success,
                    Details = op.Details,
                    MatchCount = op.MatchCount,
                    ModifiedLines = op.ModifiedLineNumbers
                }).ToList()
            };

            var json = JsonSerializer.Serialize(result, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Success] File edited successfully. Applied {editResult.AppliedOperations.Count} operation(s).\n\n{json}";
        }

        // Data structures for edit functionality
        public class EditOperation
        {
            public string Type { get; set; } = ""; // findReplace, insertLine, deleteLine, modifyLine, append, prepend, insertAtPosition, replaceSection
            
            // For findReplace
            public string? FindText { get; set; }
            public string? ReplaceText { get; set; }
            public bool UseRegex { get; set; } = false;
            public bool IgnoreCase { get; set; } = false;
            
            // For line operations
            public int LineNumber { get; set; } = 1;
            
            // For section operations
            public int StartLine { get; set; } = 1;
            public int EndLine { get; set; } = 1;
            
            // For position operations
            public int Position { get; set; } = 0;
            
            // For content operations
            public string? Content { get; set; }
        }

        public class FileEditValidation
        {
            public string FilePath { get; set; } = "";
            public string FullPath { get; set; } = "";
            public FileInfo? FileInfo { get; set; }
            public bool IsValid { get; set; }
            public string? Error { get; set; }
            public bool IsUnityAsset { get; set; }
        }

        public class OperationValidation
        {
            public bool IsValid { get; set; } = true;
            public string? ErrorMessage { get; set; }
        }

        public class EditOperationResult
        {
            public bool Success { get; set; }
            public string? ErrorMessage { get; set; }
            public string[] ModifiedLines { get; set; } = Array.Empty<string>();
            public List<AppliedOperation> AppliedOperations { get; set; } = new();
            public int OriginalLineCount { get; set; }
            public int ModifiedLineCount { get; set; }
        }

        public class AppliedOperation
        {
            public EditOperation Operation { get; set; } = new();
            public bool Success { get; set; }
            public string? ErrorMessage { get; set; }
            public string? Details { get; set; }
            public int MatchCount { get; set; }
            public List<int> ModifiedLineNumbers { get; set; } = new();
            public int OriginalLineCount { get; set; }
            public int ModifiedLineCount { get; set; }
        }

        public static class EditError
        {
            public static string EmptyFilePath()
                => "[Error] File path is empty. Please provide a valid file path to edit.";

            public static string NoOperationsSpecified()
                => "[Error] No edit operations specified. Please provide an array of operations to perform.";

            public static string FileWriteFailed(string path, string reason)
                => $"[Error] Failed to write changes to file '{path}': {reason}";

            public static string InvalidOperation(string operation)
                => $"[Error] Invalid operation type '{operation}'. Valid types: findReplace, insertLine, deleteLine, modifyLine, append, prepend, insertAtPosition, replaceSection";

            public static string LineOutOfRange(int lineNumber, int maxLines)
                => $"[Error] Line number {lineNumber} is out of range. File has {maxLines} lines (valid range: 1-{maxLines}).";

            public static string PositionOutOfRange(int position, int maxPosition)
                => $"[Error] Position {position} is out of range. File has {maxPosition} characters (valid range: 0-{maxPosition}).";
        }
    }
}
