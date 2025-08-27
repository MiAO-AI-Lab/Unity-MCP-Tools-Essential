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
using UnityEngine;

namespace com.MiAO.MCP.Essential.Tools
{
    public partial class Tool_Files
    {
        [McpPluginTool
        (
            "Files_Search",
            Title = "Advanced File Search & Discovery"
        )]
        [Description(@"Advanced file search and discovery capabilities for metadata, filenames, and project analysis.
- Filename Search: Find files by name patterns without reading content
- Metadata Search: Filter by file size, modification dates, and attributes
- Duplicate Detection: Find duplicate files using content hashing
- Project Analysis: Comprehensive project structure and file analysis
- Advanced Filtering: Extension, size, date, and directory exclusion filters
- Performance Optimized: No content reading for fast metadata searches")]
        public string SearchFiles
        (
            [Description("Search pattern (regex or plain text). Use '.*' to match all filenames.")]
            string pattern,
            [Description("Root directory to search in (default: project root)")]
            string? rootPath = null,
            [Description("File extensions to include (e.g., '.cs,.json,.txt'). Empty for all text files.")]
            string? fileTypes = null,
            [Description("Directories to exclude (e.g., 'Library,Temp,Logs')")]
            string? excludeDirs = "Library,Temp,Logs,obj,bin",
            [Description("Search subdirectories recursively (default: true)")]
            bool recursive = true,
            [Description("Case insensitive search (default: false)")]
            bool ignoreCase = false,
            [Description("Use regex pattern matching (default: true)")]
            bool useRegex = true,
            [Description("Return mode: 'matches' (matching lines only), 'content' (full file content), 'summary' (file paths and match counts)")]
            string returnMode = "matches",
            [Description("Maximum file size in KB to search (default: 1000KB)")]
            int maxFileSizeKB = 1000,
            [Description("Maximum number of matching files to return (default: 50)")]
            int maxFiles = 50,

            [Description("Specific file paths to search (for targeted search)")]
            string[]? specificFiles = null,
            [Description("Search mode: 'filename', 'metadata', 'duplicates', 'analysis'")]
            string searchMode = "metadata",
            [Description("For filename mode: search file names instead of contents")]
            string? filenamePattern = null,
            [Description("Minimum file size in bytes (for metadata filtering)")]
            long? minFileSize = null,
            [Description("Maximum file size in bytes (for metadata filtering)")]
            long? maxFileSize = null,
            [Description("Files modified after this date (yyyy-MM-dd or yyyy-MM-ddTHH:mm:ss)")]
            string? modifiedAfter = null,
            [Description("Files modified before this date (yyyy-MM-dd or yyyy-MM-ddTHH:mm:ss)")]
            string? modifiedBefore = null,
            [Description("Include detailed file metadata in results")]
            bool includeMetadata = false,
            [Description("For duplicate mode: minimum file size to check for duplicates (default: 1KB)")]
            long minDuplicateSize = 1024,
            [Description("For analysis mode: analysis type ('scan', 'structure', 'files', 'content')")]
            string? analysisType = null,
            [Description("For analysis mode: maximum directory depth to scan (-1 for unlimited, default: 3)")]
            int maxDepth = 3
        )
        {
            return MainThread.Instance.Run(() =>
            {
                try
                {
                                    return SearchFilesInternal(pattern, rootPath, fileTypes, excludeDirs, recursive, 
                    ignoreCase, useRegex, returnMode, maxFileSizeKB, maxFiles, 
                    specificFiles, searchMode, filenamePattern, minFileSize, maxFileSize, 
                    modifiedAfter, modifiedBefore, includeMetadata, minDuplicateSize, analysisType, maxDepth);
                }
                catch (Exception ex)
                {
                    return $"[Error] File search failed: {ex.Message}";
                }
            });
        }

        private string SearchFilesInternal(string pattern, string? rootPath, string? fileTypes, 
            string? excludeDirs, bool recursive, bool ignoreCase, bool useRegex, string returnMode,
            int maxFileSizeKB, int maxFiles, string[]? specificFiles, string searchMode, string? filenamePattern,
            long? minFileSize, long? maxFileSize, string? modifiedAfter, string? modifiedBefore,
            bool includeMetadata, long minDuplicateSize, string? analysisType, int maxDepth)
        {
            // Validate inputs
            var normalizedSearchMode = searchMode.ToLower();
            var validSearchModes = new[] { "filename", "metadata", "duplicates", "analysis" };
            if (!validSearchModes.Contains(normalizedSearchMode))
                return SearchError.InvalidSearchMode(searchMode);

            if (normalizedSearchMode == "filename" && string.IsNullOrEmpty(pattern) && string.IsNullOrEmpty(filenamePattern))
                return SearchError.EmptyPattern();

            if (!IsValidReturnMode(returnMode))
                return SearchError.InvalidReturnMode(returnMode);

            // For filename search, use filenamePattern if provided, otherwise use pattern
            var effectivePattern = normalizedSearchMode == "filename" && !string.IsNullOrEmpty(filenamePattern) 
                ? filenamePattern : pattern;

            // Setup search parameters
            var projectRoot = string.IsNullOrEmpty(rootPath) ? Application.dataPath.Replace("/Assets", "") : rootPath;
            projectRoot = Path.GetFullPath(projectRoot);
            var excludeList = ParseExcludeDirectories(excludeDirs);
            var fileTypeList = ParseFileTypes(fileTypes, includeAllTextFiles: true);
            var maxSize = maxFileSizeKB * 1024;

            // Compile regex if needed
            Regex? regex = null;
            if (useRegex)
            {
                try
                {
                    var regexOptions = RegexOptions.Compiled;
                    if (ignoreCase) regexOptions |= RegexOptions.IgnoreCase;
                    regex = new Regex(pattern, regexOptions);
                }
                catch (ArgumentException ex)
                {
                    return SearchError.InvalidRegexPattern(pattern, ex.Message);
                }
            }

            // Parse date filters if provided
            DateTime? afterDate = null, beforeDate = null;
            if (!string.IsNullOrEmpty(modifiedAfter) && !TryParseDate(modifiedAfter, out afterDate))
                return SearchError.InvalidDate("modifiedAfter", modifiedAfter);
            if (!string.IsNullOrEmpty(modifiedBefore) && !TryParseDate(modifiedBefore, out beforeDate))
                return SearchError.InvalidDate("modifiedBefore", modifiedBefore);

            // Get files to search with enhanced filtering
            var filesToSearch = GetFilesToSearchEnhanced(projectRoot, specificFiles, excludeList, fileTypeList, 
                maxSize, recursive, minFileSize, maxFileSize, afterDate, beforeDate);
            
            if (!filesToSearch.Any())
                return SearchError.NoFilesToSearch();

            // Route to appropriate search method based on mode
            return normalizedSearchMode switch
            {
                "filename" => PerformFilenameSearch(filesToSearch, effectivePattern, ignoreCase, useRegex, 
                    returnMode, maxFiles, includeMetadata, projectRoot),
                "metadata" => PerformMetadataSearch(filesToSearch, returnMode, maxFiles, projectRoot),
                "duplicates" => PerformDuplicateSearch(filesToSearch, minDuplicateSize, returnMode, maxFiles, projectRoot),
                "analysis" => PerformAnalysisSearch(analysisType, projectRoot, fileTypeList, excludeList, 
                    maxDepth, maxSize, includeMetadata, specificFiles, returnMode),
                _ => SearchError.InvalidSearchMode(searchMode)
            };
        }

        private bool TryParseDate(string dateString, out DateTime? date)
        {
            DateTime parsedDate;
            if (DateTime.TryParse(dateString, out parsedDate))
            {
                date = parsedDate;
                return true;
            }
            date = null;
            return false;
        }

        private List<FileInfo> GetFilesToSearchEnhanced(string projectRoot, string[]? specificFiles, 
            HashSet<string> excludeDirs, HashSet<string> fileTypes, long maxSize, bool recursive,
            long? minFileSize, long? maxFileSize, DateTime? afterDate, DateTime? beforeDate)
        {
            var files = GetFilesToSearch(projectRoot, specificFiles, excludeDirs, fileTypes, maxSize, recursive);
            
            // Apply additional metadata filters
            return files.Where(file => 
            {
                // Size filters
                if (minFileSize.HasValue && file.Length < minFileSize.Value) return false;
                if (maxFileSize.HasValue && file.Length > maxFileSize.Value) return false;
                
                // Date filters
                if (afterDate.HasValue && file.LastWriteTime < afterDate.Value) return false;
                if (beforeDate.HasValue && file.LastWriteTime > beforeDate.Value) return false;
                
                return true;
            }).ToList();
        }



        private string PerformFilenameSearch(List<FileInfo> files, string pattern, bool ignoreCase, bool useRegex, 
            string returnMode, int maxFiles, bool includeMetadata, string projectRoot)
        {
            var searchResults = new List<FileSearchResult>();
            var filesProcessed = 0;

            Regex? regex = null;
            if (useRegex && !string.IsNullOrEmpty(pattern))
            {
                try
                {
                    var regexOptions = RegexOptions.Compiled;
                    if (ignoreCase) regexOptions |= RegexOptions.IgnoreCase;
                    regex = new Regex(pattern, regexOptions);
                }
                catch (ArgumentException ex)
                {
                    return SearchError.InvalidRegexPattern(pattern, ex.Message);
                }
            }

            foreach (var file in files.Take(maxFiles))
            {
                try
                {
                    var fileName = file.Name;
                    bool matches = false;

                    if (useRegex && regex != null)
                    {
                        matches = regex.IsMatch(fileName);
                    }
                    else if (!string.IsNullOrEmpty(pattern))
                    {
                        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                        matches = fileName.Contains(pattern, comparison);
                    }
                    else
                    {
                        matches = true; // No pattern means match all
                    }

                    if (matches)
                    {
                        var result = new FileSearchResult
                        {
                            FilePath = file.FullName,
                            RelativePath = FileUtils.GetRelativePath(projectRoot, file.FullName),
                            FileSize = file.Length,
                            LastModified = file.LastWriteTime,
                            HasMatches = true,
                            MatchCount = 1
                        };

                                            if (includeMetadata)
                    {
                        result.FileMetadata = FileUtils.CreateFileMetadata(file, projectRoot);
                    }

                        searchResults.Add(result);
                    }
                    
                    filesProcessed++;
                }
                catch (Exception ex)
                {
                    searchResults.Add(new FileSearchResult
                    {
                        FilePath = file.FullName,
                        RelativePath = FileUtils.GetRelativePath(projectRoot, file.FullName),
                        Error = $"Failed to process filename: {ex.Message}",
                        HasMatches = false
                    });
                }
            }

            return FormatSearchResults(searchResults, returnMode, filesProcessed, pattern, projectRoot);
        }

        private string PerformMetadataSearch(List<FileInfo> files, string returnMode, int maxFiles, string projectRoot)
        {
            var searchResults = new List<FileSearchResult>();

            foreach (var file in files.Take(maxFiles))
            {
                try
                {
                    var result = new FileSearchResult
                    {
                        FilePath = file.FullName,
                        RelativePath = FileUtils.GetRelativePath(projectRoot, file.FullName),
                        FileSize = file.Length,
                        LastModified = file.LastWriteTime,
                        HasMatches = true,
                        MatchCount = 1,
                        FileMetadata = FileUtils.CreateFileMetadata(file, projectRoot)
                    };

                    searchResults.Add(result);
                }
                catch (Exception ex)
                {
                    searchResults.Add(new FileSearchResult
                    {
                        FilePath = file.FullName,
                        RelativePath = FileUtils.GetRelativePath(projectRoot, file.FullName),
                        Error = $"Failed to get metadata: {ex.Message}",
                        HasMatches = false
                    });
                }
            }

            return FormatSearchResults(searchResults, returnMode, files.Count, "metadata", projectRoot);
        }

        private string PerformDuplicateSearch(List<FileInfo> files, long minDuplicateSize, string returnMode, int maxFiles, string projectRoot)
        {
            var fileHashes = new Dictionary<string, List<FileInfo>>();
            var searchResults = new List<FileSearchResult>();

            // Filter files by minimum size
            var filesToCheck = files.Where(f => f.Length >= minDuplicateSize).ToList();

            foreach (var file in filesToCheck)
            {
                try
                {
                    var hash = CalculateFileHash(file.FullName);
                    if (!fileHashes.ContainsKey(hash))
                    {
                        fileHashes[hash] = new List<FileInfo>();
                    }
                    fileHashes[hash].Add(file);
                }
                catch (Exception ex)
                {
                    searchResults.Add(new FileSearchResult
                    {
                        FilePath = file.FullName,
                        RelativePath = FileUtils.GetRelativePath(projectRoot, file.FullName),
                        Error = $"Failed to calculate hash: {ex.Message}",
                        HasMatches = false
                    });
                }
            }

            // Find duplicates (hashes with more than one file)
            var duplicateGroups = fileHashes.Where(kvp => kvp.Value.Count > 1).ToList();

            foreach (var group in duplicateGroups.Take(maxFiles))
            {
                foreach (var file in group.Value)
                {
                    var result = new FileSearchResult
                    {
                        FilePath = file.FullName,
                        RelativePath = FileUtils.GetRelativePath(projectRoot, file.FullName),
                        FileSize = file.Length,
                        LastModified = file.LastWriteTime,
                        HasMatches = true,
                        MatchCount = group.Value.Count,
                        FileMetadata = FileUtils.CreateFileMetadata(file, projectRoot)
                    };

                    // Add duplicate information
                    result.DuplicateInfo = new DuplicateFileInfo
                    {
                        Hash = group.Key,
                        TotalDuplicates = group.Value.Count,
                        DuplicateFiles = group.Value.Select(f => FileUtils.GetRelativePath(projectRoot, f.FullName)).ToList()
                    };

                    searchResults.Add(result);
                }
            }

            var summary = new
            {
                TotalFilesChecked = filesToCheck.Count,
                DuplicateGroupsFound = duplicateGroups.Count,
                TotalDuplicateFiles = searchResults.Count,
                SpaceWastedBytes = duplicateGroups.Sum(g => g.Value.Skip(1).Sum(f => f.Length))
            };

            return FormatDuplicateResults(searchResults, summary, returnMode, projectRoot);
        }



        private string CalculateFileHash(string filePath)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            using var stream = File.OpenRead(filePath);
            var hashBytes = md5.ComputeHash(stream);
            return BitConverter.ToString(hashBytes).Replace("-", "").ToLower();
        }

        private string FormatDuplicateResults(List<FileSearchResult> results, object summary, string returnMode, string projectRoot)
        {
            var output = new
            {
                Success = true,
                SearchMode = "duplicates",
                Summary = summary,
                Results = results.Select(r => new
                {
                    Path = r.RelativePath,
                    FileSize = r.FileSize,
                    Hash = r.DuplicateInfo?.Hash,
                    TotalDuplicates = r.DuplicateInfo?.TotalDuplicates,
                    DuplicateFiles = r.DuplicateInfo?.DuplicateFiles,
                    Metadata = r.FileMetadata,
                    Error = r.Error
                }).ToList()
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Success] Duplicate search completed. Found {((dynamic)summary).DuplicateGroupsFound} duplicate groups.\n\n{json}";
        }

        private string PerformAnalysisSearch(string? analysisType, string projectRoot, HashSet<string> fileTypeList,
            HashSet<string> excludeList, int maxDepth, long maxSize, bool includeMetadata, string[]? specificFiles, string returnMode)
        {
            if (string.IsNullOrEmpty(analysisType))
            {
                return SearchError.InvalidAnalysisType("Analysis type is required for analysis mode");
            }

            var normalizedAnalysisType = analysisType.ToLower();
            var validAnalysisTypes = new[] { "scan", "structure", "files", "content" };
            if (!validAnalysisTypes.Contains(normalizedAnalysisType))
            {
                return SearchError.InvalidAnalysisType(analysisType);
            }

            try
            {
                return normalizedAnalysisType switch
                {
                    "scan" => PerformFullProjectScan(projectRoot, maxDepth, fileTypeList, excludeList, maxSize, includeMetadata),
                    "structure" => GenerateProjectStructure(projectRoot, maxDepth, excludeList),
                    "files" => ListProjectFiles(projectRoot, maxDepth, excludeList, includeMetadata),
                    "content" => AnalyzeProjectContents(specificFiles, fileTypeList, maxSize, projectRoot),
                    _ => SearchError.InvalidAnalysisType(analysisType)
                };
            }
            catch (Exception ex)
            {
                return $"[Error] Analysis failed: {ex.Message}";
            }
        }

        private string PerformFullProjectScan(string projectRoot, int maxDepth, HashSet<string> fileTypeList,
            HashSet<string> excludeList, long maxSize, bool includeMetadata)
        {
            var analysis = new ProjectAnalysisResult();
            
            // Generate directory structure
            analysis.ProjectStructure = ScanProjectDirectory(projectRoot, "", maxDepth, excludeList, 0);
            
            // Get all files
            var files = GetAllProjectFiles(projectRoot, excludeList, maxDepth);
            analysis.FileSummary = GenerateProjectFileSummary(files, includeMetadata);
            
            // Include file contents if file types specified
            if (fileTypeList.Any())
            {
                analysis.FileContents = ExtractProjectFileContents(files, fileTypeList, maxSize);
            }
            
            // Add project metadata
            analysis.ProjectMetadata = new ProjectAnalysisMetadata
            {
                ProjectPath = projectRoot,
                AnalysisDate = DateTime.Now,
                TotalFiles = files.Count,
                TotalDirectories = CountProjectDirectories(projectRoot, excludeList),
                UnityVersion = Application.unityVersion,
                IncludeContents = fileTypeList.Any(),
                MaxDepth = maxDepth,
                MaxFileSizeBytes = maxSize
            };
            
            var json = JsonSerializer.Serialize(analysis, new JsonSerializerOptions 
            { 
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            
            return $"[Success] Project analysis completed.\n\n{json}";
        }

        private string GenerateProjectStructure(string projectRoot, int maxDepth, HashSet<string> excludeList)
        {
            var structure = ScanProjectDirectory(projectRoot, "", maxDepth, excludeList, 0);
            var sb = new StringBuilder();
            sb.AppendLine($"Project Directory Structure: {projectRoot}");
            sb.AppendLine(new string('=', 50));
            PrintProjectDirectoryStructure(structure, sb, "");
            
            return $"[Success] Directory structure generated.\n\n{sb.ToString()}";
        }

        private string ListProjectFiles(string projectRoot, int maxDepth, HashSet<string> excludeList, bool includeMetadata)
        {
            var files = GetAllProjectFiles(projectRoot, excludeList, maxDepth);
            var summary = GenerateProjectFileSummary(files, includeMetadata);
            
            var json = JsonSerializer.Serialize(summary, new JsonSerializerOptions 
            { 
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            
            return $"[Success] File listing completed. Found {files.Count} files.\n\n{json}";
        }

        private string AnalyzeProjectContents(string[]? specificFiles, HashSet<string> fileTypeList, long maxSize, string projectRoot)
        {
            if (specificFiles == null || specificFiles.Length == 0)
                return SearchError.NoFilesSpecified();
            
            var results = new List<ProjectFileContent>();
            
            foreach (var filePath in specificFiles)
            {
                try
                {
                    var fullPath = Path.IsPathRooted(filePath) ? filePath : Path.Combine(projectRoot, filePath);
                    var fileInfo = new FileInfo(fullPath);
                    
                    if (!fileInfo.Exists)
                    {
                        results.Add(new ProjectFileContent
                        {
                            Path = filePath,
                            Error = "File not found"
                        });
                        continue;
                    }
                    
                    if (fileInfo.Length > maxSize)
                    {
                        results.Add(new ProjectFileContent
                        {
                            Path = filePath,
                            Size = fileInfo.Length,
                            Error = $"File too large ({fileInfo.Length} bytes, max: {maxSize})"
                        });
                        continue;
                    }
                    
                    var content = IsTextFile(fileInfo.Extension, fileTypeList) 
                        ? File.ReadAllText(fullPath) 
                        : "[Binary file]";
                    
                    results.Add(new ProjectFileContent
                    {
                        Path = filePath,
                        Size = fileInfo.Length,
                        LastModified = fileInfo.LastWriteTime,
                        Content = content,
                        IsBinary = !IsTextFile(fileInfo.Extension, fileTypeList)
                    });
                }
                catch (Exception ex)
                {
                    results.Add(new ProjectFileContent
                    {
                        Path = filePath,
                        Error = ex.Message
                    });
                }
            }
            
            var json = JsonSerializer.Serialize(results, new JsonSerializerOptions 
            { 
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            
            return $"[Success] Content analysis completed for {specificFiles.Length} files.\n\n{json}";
        }

        // Analysis helper methods
        private ProjectDirectoryStructure ScanProjectDirectory(string basePath, string relativePath, int maxDepth, 
            HashSet<string> excludeList, int currentDepth)
        {
            var fullPath = Path.Combine(basePath, relativePath);
            var dirInfo = new DirectoryInfo(fullPath);
            
            var structure = new ProjectDirectoryStructure
            {
                Name = dirInfo.Name,
                Path = relativePath
            };

            try
            {
                // Add files in this directory
                var files = dirInfo.GetFiles()
                    .Where(f => !f.Name.StartsWith(".") || f.Name.EndsWith(".meta"))
                    .Select(f => f.Name)
                    .ToList();
                structure.Files.AddRange(files);

                // Add subdirectories if within depth limit
                if (currentDepth < maxDepth || maxDepth == -1)
                {
                    var subdirs = dirInfo.GetDirectories()
                        .Where(d => !excludeList.Contains(d.Name) && !d.Name.StartsWith("."))
                        .ToList();

                    foreach (var subdir in subdirs)
                    {
                        var subRelativePath = string.IsNullOrEmpty(relativePath) 
                            ? subdir.Name 
                            : $"{relativePath}/{subdir.Name}";
                        
                        var subStructure = ScanProjectDirectory(basePath, subRelativePath, maxDepth, excludeList, currentDepth + 1);
                        structure.Subdirectories.Add(subStructure);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip directories we can't access
            }

            return structure;
        }

        private List<FileInfo> GetAllProjectFiles(string projectRoot, HashSet<string> excludeList, int maxDepth)
        {
            var files = new List<FileInfo>();
            GetAllProjectFilesRecursive(projectRoot, projectRoot, excludeList, maxDepth, 0, files);
            return files;
        }

        private void GetAllProjectFilesRecursive(string basePath, string currentPath, HashSet<string> excludeList, 
            int maxDepth, int currentDepth, List<FileInfo> files)
        {
            if (currentDepth > maxDepth && maxDepth != -1) return;

            try
            {
                var dirInfo = new DirectoryInfo(currentPath);
                
                // Add files in current directory
                files.AddRange(dirInfo.GetFiles().Where(f => !f.Name.StartsWith(".") || f.Name.EndsWith(".meta")));

                // Recurse into subdirectories
                foreach (var subdir in dirInfo.GetDirectories())
                {
                    if (!excludeList.Contains(subdir.Name) && !subdir.Name.StartsWith("."))
                    {
                        GetAllProjectFilesRecursive(basePath, subdir.FullName, excludeList, maxDepth, currentDepth + 1, files);
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip directories we can't access
            }
        }

        private ProjectFileSummary GenerateProjectFileSummary(List<FileInfo> files, bool includeMetadata)
        {
            var summary = new ProjectFileSummary
            {
                TotalFiles = files.Count,
                TotalSizeBytes = files.Sum(f => f.Length)
            };

            // Group by extension
            summary.FilesByExtension = files
                .GroupBy(f => f.Extension.ToLower())
                .ToDictionary(g => g.Key, g => g.Count());

            if (includeMetadata)
            {
                // Find largest files (top 10)
                summary.LargestFiles = files
                    .OrderByDescending(f => f.Length)
                    .Take(10)
                    .Select(f => new ProjectFileInfo
                    {
                        Path = f.FullName,
                        Size = f.Length,
                        LastModified = f.LastWriteTime,
                        Extension = f.Extension
                    })
                    .ToList();

                // Find most recently modified files (top 10)
                summary.RecentFiles = files
                    .OrderByDescending(f => f.LastWriteTime)
                    .Take(10)
                    .Select(f => new ProjectFileInfo
                    {
                        Path = f.FullName,
                        Size = f.Length,
                        LastModified = f.LastWriteTime,
                        Extension = f.Extension
                    })
                    .ToList();
            }

            return summary;
        }

        private List<ProjectFileContent> ExtractProjectFileContents(List<FileInfo> files, HashSet<string> fileTypeList, long maxSize)
        {
            var contents = new List<ProjectFileContent>();

            foreach (var file in files)
            {
                try
                {
                    if (file.Length > maxSize)
                    {
                        contents.Add(new ProjectFileContent
                        {
                            Path = file.FullName,
                            Size = file.Length,
                            LastModified = file.LastWriteTime,
                            Error = $"File too large ({file.Length} bytes)"
                        });
                        continue;
                    }

                    if (!IsTextFile(file.Extension, fileTypeList))
                    {
                        contents.Add(new ProjectFileContent
                        {
                            Path = file.FullName,
                            Size = file.Length,
                            LastModified = file.LastWriteTime,
                            Content = "[Binary file]",
                            IsBinary = true
                        });
                        continue;
                    }

                    var content = File.ReadAllText(file.FullName);
                    contents.Add(new ProjectFileContent
                    {
                        Path = file.FullName,
                        Size = file.Length,
                        LastModified = file.LastWriteTime,
                        Content = content,
                        IsBinary = false
                    });
                }
                catch (Exception ex)
                {
                    contents.Add(new ProjectFileContent
                    {
                        Path = file.FullName,
                        Size = file.Length,
                        LastModified = file.LastWriteTime,
                        Error = ex.Message
                    });
                }
            }

            return contents;
        }

        private void PrintProjectDirectoryStructure(ProjectDirectoryStructure structure, StringBuilder sb, string indent)
        {
            sb.AppendLine($"{indent}📁 {structure.Name}/");
            var fileIndent = indent + "  ";
            
            foreach (var file in structure.Files)
            {
                sb.AppendLine($"{fileIndent}📄 {file}");
            }

            foreach (var subdir in structure.Subdirectories)
            {
                PrintProjectDirectoryStructure(subdir, sb, indent + "  ");
            }
        }

        private int CountProjectDirectories(string projectRoot, HashSet<string> excludeList)
        {
            return CountProjectDirectoriesRecursive(projectRoot, excludeList);
        }

        private int CountProjectDirectoriesRecursive(string currentPath, HashSet<string> excludeList)
        {
            try
            {
                var dirInfo = new DirectoryInfo(currentPath);
                int count = 1; // Count current directory

                foreach (var subdir in dirInfo.GetDirectories())
                {
                    if (!excludeList.Contains(subdir.Name) && !subdir.Name.StartsWith("."))
                    {
                        count += CountProjectDirectoriesRecursive(subdir.FullName, excludeList);
                    }
                }

                return count;
            }
            catch (UnauthorizedAccessException)
            {
                return 1; // Just count the current directory if we can't access subdirs
            }
        }

        private bool IsTextFile(string extension, HashSet<string> fileTypeList)
        {
            if (fileTypeList.Count == 0)
            {
                // Default text file extensions
                var defaultTextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".cs", ".js", ".json", ".xml", ".yaml", ".yml", ".txt", ".md", 
                    ".asmdef", ".unity", ".asset", ".prefab", ".mat", ".cfg", ".ini"
                };
                return defaultTextExtensions.Contains(extension);
            }

            return fileTypeList.Contains(extension);
        }









        private List<FileInfo> GetFilesToSearch(string projectRoot, string[]? specificFiles, 
            HashSet<string> excludeDirs, HashSet<string> fileTypes, long maxSize, bool recursive)
        {
            var files = new List<FileInfo>();

            if (specificFiles?.Length > 0)
            {
                // Search specific files
                foreach (var filePath in specificFiles)
                {
                    var fullPath = Path.IsPathRooted(filePath) ? filePath : Path.Combine(projectRoot, filePath);
                    if (File.Exists(fullPath))
                    {
                        var fileInfo = new FileInfo(fullPath);
                        if (ShouldIncludeFile(fileInfo, fileTypes, maxSize))
                        {
                            files.Add(fileInfo);
                        }
                    }
                }
            }
            else
            {
                // Search directory tree
                var rootDir = new DirectoryInfo(projectRoot);
                CollectSearchableFiles(rootDir, files, excludeDirs, fileTypes, maxSize, recursive, 0);
            }

            return files;
        }

        private void CollectSearchableFiles(DirectoryInfo directory, List<FileInfo> files, 
            HashSet<string> excludeDirs, HashSet<string> fileTypes, long maxSize, bool recursive, int depth)
        {
            if (!directory.Exists) return;

            try
            {
                // Add files from current directory
                foreach (var file in directory.GetFiles())
                {
                    if (ShouldIncludeFile(file, fileTypes, maxSize))
                    {
                        files.Add(file);
                    }
                }

                // Recurse into subdirectories if enabled
                if (recursive)
                {
                    foreach (var subDir in directory.GetDirectories())
                    {
                        if (!excludeDirs.Contains(subDir.Name) && depth < 50) // Prevent infinite recursion
                        {
                            CollectSearchableFiles(subDir, files, excludeDirs, fileTypes, maxSize, recursive, depth + 1);
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip directories we can't access
            }
        }

        private bool ShouldIncludeFile(FileInfo file, HashSet<string> allowedTypes, long maxSize)
        {
            if (file.Length > maxSize) return false;
            if (allowedTypes.Count == 0) return IsTextFile(file.Extension);
            return allowedTypes.Contains(file.Extension.ToLower());
        }

        private bool IsTextFile(string extension)
        {
            var textExtensions = new HashSet<string> 
            { 
                ".cs", ".js", ".json", ".txt", ".md", ".xml", ".yaml", ".yml", 
                ".asmdef", ".shader", ".cginc", ".hlsl", ".compute", ".cfg", 
                ".ini", ".log", ".py", ".cpp", ".h", ".hpp", ".c", ".html", 
                ".css", ".scss", ".sass", ".less", ".sql", ".php", ".rb", 
                ".java", ".kt", ".swift", ".go", ".rs", ".ts", ".jsx", ".tsx",
                ".vue", ".svelte", ".bat", ".sh", ".ps1", ".gitignore", ".gitattributes"
            };
            return textExtensions.Contains(extension.ToLower());
        }

        private HashSet<string> ParseFileTypes(string? fileTypes, bool includeAllTextFiles = false)
        {
            if (string.IsNullOrEmpty(fileTypes))
            {
                return includeAllTextFiles ? new HashSet<string>() :
                    new HashSet<string> { ".cs", ".js", ".json", ".txt", ".md", ".xml", ".yaml", ".yml" };
            }

            return fileTypes.Split(',')
                .Select(t => t.Trim())
                .Select(t => t.StartsWith(".") ? t : "." + t)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private HashSet<string> ParseExcludeDirectories(string? excludeDirs)
        {
            if (string.IsNullOrEmpty(excludeDirs))
            {
                // Default excluded directories
                return new HashSet<string> { "Library", "Temp", "Logs", "obj", "bin" };
            }

            return excludeDirs.Split(',')
                .Select(d => d.Trim())
                .Where(d => !string.IsNullOrEmpty(d))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private bool IsValidReturnMode(string mode)
        {
            var validModes = new[] { "matches", "summary" };
            return validModes.Contains(mode.ToLower());
        }



        private string FormatSearchResults(List<FileSearchResult> results, string returnMode, 
            int filesProcessed, string pattern, string projectRoot)
        {
            var summary = new SearchSummary
            {
                SearchPattern = pattern,
                FilesProcessed = filesProcessed,
                FilesWithMatches = results.Count(r => r.HasMatches),
                TotalMatches = results.Sum(r => r.MatchCount),
                SearchTime = DateTime.Now,
                ReturnMode = returnMode
            };

            return returnMode.ToLower() switch
            {
                "summary" => FormatSummaryResults(results, summary),
                "matches" or _ => FormatMatchResults(results, summary)
            };
        }

        private string FormatSummaryResults(List<FileSearchResult> results, SearchSummary summary)
        {
            var output = new
            {
                Summary = summary,
                Files = results.Select(r => new
                {
                    Path = r.RelativePath,
                    MatchCount = r.MatchCount,
                    FileSize = r.FileSize,
                    Error = r.Error
                }).ToList()
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Success] Search completed. Found {summary.TotalMatches} matches in {summary.FilesWithMatches} files.\n\n{json}";
        }



        private string FormatMatchResults(List<FileSearchResult> results, SearchSummary summary)
        {
            var output = new
            {
                Summary = summary,
                Results = results.Where(r => r.HasMatches).Select(r => new
                {
                    Path = r.RelativePath,
                    FileSize = r.FileSize,
                    MatchCount = r.MatchCount,
                    Error = r.Error
                }).ToList()
            };

            var json = JsonSerializer.Serialize(output, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });

            return $"[Success] Pattern search completed. Found {summary.TotalMatches} matches in {summary.FilesWithMatches} files.\n\n{json}";
        }

        // Data structures for Greb functionality
        public class FileSearchResult
        {
            public string FilePath { get; set; } = "";
            public string RelativePath { get; set; } = "";
            public long FileSize { get; set; }
            public DateTime LastModified { get; set; }
            public bool HasMatches { get; set; }
            public int MatchCount { get; set; }
            public string? Error { get; set; }
            public FileMetadata? FileMetadata { get; set; }
            public DuplicateFileInfo? DuplicateInfo { get; set; }
        }



        public class DuplicateFileInfo
        {
            public string Hash { get; set; } = "";
            public int TotalDuplicates { get; set; }
            public List<string> DuplicateFiles { get; set; } = new();
        }

        // Analysis-specific data structures
        public class ProjectAnalysisResult
        {
            public ProjectAnalysisMetadata? ProjectMetadata { get; set; }
            public ProjectDirectoryStructure? ProjectStructure { get; set; }
            public ProjectFileSummary? FileSummary { get; set; }
            public List<ProjectFileContent>? FileContents { get; set; }
        }

        public class ProjectAnalysisMetadata
        {
            public string ProjectPath { get; set; } = "";
            public DateTime AnalysisDate { get; set; }
            public int TotalFiles { get; set; }
            public int TotalDirectories { get; set; }
            public string UnityVersion { get; set; } = "";
            public bool IncludeContents { get; set; }
            public int MaxDepth { get; set; }
            public long MaxFileSizeBytes { get; set; }
        }

        public class ProjectDirectoryStructure
        {
            public string Name { get; set; } = "";
            public string Path { get; set; } = "";
            public List<string> Files { get; set; } = new();
            public List<ProjectDirectoryStructure> Subdirectories { get; set; } = new();
        }

        public class ProjectFileSummary
        {
            public int TotalFiles { get; set; }
            public long TotalSizeBytes { get; set; }
            public Dictionary<string, int> FilesByExtension { get; set; } = new();
            public List<ProjectFileInfo> LargestFiles { get; set; } = new();
            public List<ProjectFileInfo> RecentFiles { get; set; } = new();
        }

        public class ProjectFileInfo
        {
            public string Path { get; set; } = "";
            public long Size { get; set; }
            public DateTime LastModified { get; set; }
            public string Extension { get; set; } = "";
        }

        public class ProjectFileContent
        {
            public string Path { get; set; } = "";
            public long Size { get; set; }
            public DateTime LastModified { get; set; }
            public string? Content { get; set; }
            public bool IsBinary { get; set; }
            public string? Error { get; set; }
        }



        public class SearchSummary
        {
            public string SearchPattern { get; set; } = "";
            public int FilesProcessed { get; set; }
            public int FilesWithMatches { get; set; }
            public int TotalMatches { get; set; }
            public DateTime SearchTime { get; set; }
            public string ReturnMode { get; set; } = "";
        }

        public static class SearchError
        {
            public static string EmptyPattern()
                => "[Error] Search pattern is empty. Please provide a valid search pattern.";

            public static string InvalidRegexPattern(string pattern, string error)
                => $"[Error] Invalid regex pattern '{pattern}': {error}";

            public static string InvalidReturnMode(string mode)
                => $"[Error] Invalid return mode '{mode}'. Valid modes: 'matches', 'summary'";

            public static string InvalidSearchMode(string mode)
                => $"[Error] Invalid search mode '{mode}'. Valid modes: 'filename', 'metadata', 'duplicates', 'analysis'";

            public static string InvalidDate(string parameter, string value)
                => $"[Error] Invalid date format for '{parameter}': '{value}'. Use yyyy-MM-dd or yyyy-MM-ddTHH:mm:ss format.";

            public static string InvalidAnalysisType(string analysisType)
                => $"[Error] Invalid analysis type '{analysisType}'. Valid types: 'scan', 'structure', 'files', 'content'";

            public static string NoFilesSpecified()
                => "[Error] No files specified for analysis. Please provide specific file paths.";

            public static string NoFilesToSearch()
                => "[Error] No files found to search. Check your file type filters and directory paths.";
        }
    }
}
