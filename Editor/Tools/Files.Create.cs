#pragma warning disable CS8632
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using com.IvanMurzak.ReflectorNet.Utils;
using com.MiAO.MCP.Common;
using UnityEditor;
using UnityEngine;

namespace com.MiAO.MCP.Essential.Tools
{
    public partial class Tool_Files
    {
        [McpPluginTool
        (
            "Files_Create",
            Title = "Create File"
        )]
        [Description(@"Create new files in the Unity project with custom content.
- Supports various file types (scripts, configs, assets, etc.)
- Automatically creates necessary directories
- Generates Unity meta files for assets
- Validates file paths and names for security
- Handles file encoding and line endings appropriately")]
        public string CreateFile
        (
            [Description("File path relative to project root. Example: 'Assets/Scripts/PlayerController.cs' or 'ProjectSettings/MyConfig.json'")]
            string filePath,
            [Description("Content of the file to create")]
            string content,
            [Description("Whether to overwrite existing file if it exists (default: false)")]
            bool overwrite = false,
            [Description("Text encoding for the file. Options: 'utf8', 'utf8-bom', 'ascii' (default: 'utf8')")]
            string encoding = "utf8",
            [Description("Line ending style. Options: 'lf', 'crlf', 'auto' (default: 'auto' - uses system default)")]
            string lineEndings = "auto",
            [Description("Whether to automatically refresh AssetDatabase after creation (default: true)")]
            bool refreshAssets = true,
            [Description("Whether to automatically generate Unity .meta file for assets (default: true)")]
            bool generateMetaFile = true
        )
        {
            return MainThread.Instance.Run(() =>
            {
                try
                {
                    return CreateFileInternal(filePath, content, overwrite, encoding, lineEndings, refreshAssets, generateMetaFile);
                }
                catch (Exception ex)
                {
                    return $"[Error] Unexpected error creating file: {ex.Message}";
                }
            });
        }

        private string CreateFileInternal(string filePath, string content, bool overwrite, string encoding, 
            string lineEndings, bool refreshAssets, bool generateMetaFile)
        {
            // Validate inputs
            if (string.IsNullOrWhiteSpace(filePath))
                return Error.EmptyFilePath();

            if (content == null)
                content = string.Empty;

            // Normalize path
            filePath = filePath.Replace('\\', '/').Trim();
            
            // Security validations
            if (filePath.Contains(".."))
                return Error.PathTraversalAttempt(filePath);

            var fileName = Path.GetFileName(filePath);
            if (string.IsNullOrWhiteSpace(fileName))
                return Error.EmptyFileName();

            if (ContainsInvalidFileNameCharacters(fileName))
                return Error.FileNameContainsInvalidCharacters(fileName);

            var extension = Path.GetExtension(filePath).ToLower();
            if (!IsAllowedFileExtension(extension))
                return Error.InvalidFileExtension(extension);

            // Determine full path
            var projectRoot = Application.dataPath.Replace("/Assets", "");
            projectRoot = Path.GetFullPath(projectRoot);
            var fullPath = Path.IsPathRooted(filePath) ? filePath : Path.Combine(projectRoot, filePath);
            fullPath = Path.GetFullPath(fullPath);

            // Ensure the path is within the project directory
            if (!fullPath.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                return Error.InvalidPath(filePath);

            // Check if file exists
            if (File.Exists(fullPath) && !overwrite)
                return Error.FileAlreadyExists(filePath);

            // Create directory if it doesn't exist
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                try
                {
                    Directory.CreateDirectory(directory);
                }
                catch (Exception ex)
                {
                    return Error.DirectoryCreationFailed(directory, ex.Message);
                }
            }

            // Process content
            var processedContent = ProcessFileContent(content, lineEndings, extension);

            // Create file
            try
            {
                var fileEncoding = GetEncoding(encoding);
                File.WriteAllText(fullPath, processedContent, fileEncoding);
            }
            catch (Exception ex)
            {
                return Error.FileCreationFailed(filePath, ex.Message);
            }

            // Generate meta file for Unity assets
            if (generateMetaFile && ShouldGenerateMetaFile(filePath))
            {
                GenerateUnityMetaFile(fullPath, extension);
            }

            // Refresh AssetDatabase
            if (refreshAssets)
            {
                AssetDatabase.Refresh();
            }

            var fileInfo = new FileInfo(fullPath);
            return $"[Success] File created successfully at '{filePath}'.\n" +
                   $"Size: {fileInfo.Length} bytes\n" +
                   $"Encoding: {encoding}\n" +
                   $"Line endings: {lineEndings}\n" +
                   $"Meta file: {(generateMetaFile && ShouldGenerateMetaFile(filePath) ? "Generated" : "Not applicable")}";
        }

        private string ProcessFileContent(string content, string lineEndings, string extension)
        {
            // Add appropriate headers/templates based on file type
            content = AddFileTypeSpecificContent(content, extension);

            // Handle line endings
            content = ProcessLineEndings(content, lineEndings);

            return content;
        }

        private string AddFileTypeSpecificContent(string content, string extension)
        {
            // Add namespace and basic structure for C# files if content is minimal
            if (extension == ".cs" && (string.IsNullOrWhiteSpace(content) || content.Trim().Length < 50))
            {
                var className = Path.GetFileNameWithoutExtension(Path.GetTempFileName()).Replace("tmp", "Class");
                if (content.Trim().Length > 0)
                {
                    return content; // User provided content, don't modify
                }
                
                return $@"using System;
using UnityEngine;

public class {className}
{{
    // TODO: Implement class functionality
}}";
            }

            // Add basic JSON structure if content is empty
            if (extension == ".json" && string.IsNullOrWhiteSpace(content))
            {
                return "{\n    \n}";
            }

            // Add basic YAML structure if content is empty
            if ((extension == ".yaml" || extension == ".yml") && string.IsNullOrWhiteSpace(content))
            {
                return "# YAML configuration file\n";
            }

            return content;
        }

        private string ProcessLineEndings(string content, string lineEndings)
        {
            return lineEndings.ToLower() switch
            {
                "lf" => content.Replace("\r\n", "\n").Replace("\r", "\n"),
                "crlf" => content.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n"),
                "auto" => content, // Use system default
                _ => content
            };
        }

        private bool ContainsInvalidFileNameCharacters(string fileName)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            return fileName.Any(c => invalidChars.Contains(c) || char.IsControl(c));
        }

        private bool IsAllowedFileExtension(string extension)
        {
            var allowedExtensions = new[]
            {
                ".cs", ".js", ".json", ".txt", ".md", ".xml", ".yaml", ".yml", 
                ".asmdef", ".unity", ".asset", ".prefab", ".mat", ".shader", 
                ".cginc", ".hlsl", ".compute", ".cfg", ".ini", ".log"
            };
            
            return string.IsNullOrEmpty(extension) || allowedExtensions.Contains(extension);
        }

        private Encoding GetEncoding(string encodingName)
        {
            return encodingName.ToLower() switch
            {
                "utf8-bom" => new UTF8Encoding(true),
                "ascii" => Encoding.ASCII,
                "utf8" or _ => new UTF8Encoding(false)
            };
        }

        private bool ShouldGenerateMetaFile(string filePath)
        {
            // Generate meta files for assets within the Assets folder
            return filePath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase);
        }

        private void GenerateUnityMetaFile(string fullPath, string extension)
        {
            var metaPath = fullPath + ".meta";
            
            if (File.Exists(metaPath))
                return; // Meta file already exists

            var guid = System.Guid.NewGuid().ToString("N");
            var metaContent = GenerateMetaFileContent(extension, guid);

            try
            {
                File.WriteAllText(metaPath, metaContent, new UTF8Encoding(false));
            }
            catch
            {
                // If meta file creation fails, it's not critical
            }
        }

        private string GenerateMetaFileContent(string extension, string guid)
        {
            var importer = extension switch
            {
                ".cs" => "MonoImporter",
                ".js" => "MonoImporter", 
                ".json" or ".txt" or ".md" or ".xml" or ".yaml" or ".yml" or ".cfg" or ".ini" or ".log" => "TextScriptImporter",
                ".asmdef" => "AssemblyDefinitionImporter",
                ".shader" or ".cginc" or ".hlsl" or ".compute" => "ShaderImporter",
                _ => "DefaultImporter"
            };

            return $@"fileFormatVersion: 2
guid: {guid}
{importer}:
  externalObjects: {{}}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {{instanceID: 0}}
  userData: 
  assetLabel: 
  assetBundleVariant: ";
        }
    }
}
