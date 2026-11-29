using Scriban;

namespace Fantasy.ProtocolExport;

public static class TemplateHelper
{
    private const string TemplateDirectoryName = "Templates";

    public static void ValidateTemplate(string language, bool includeInner = false)
    {
        var templates = new List<string> { "opcode.sbn", "enum.sbn", "outer_message.sbn", "outer_helper.sbn", "roaming_type.sbn" };
        if (includeInner)
        {
            templates.Add("inner_message.sbn");
        }

        foreach (var templateName in templates)
        {
            var templatePath = GetTemplatePath(language, templateName);
            if (!File.Exists(templatePath))
            {
                throw new FileNotFoundException($"模板文件 '{templatePath}' 不存在。", templatePath);
            }
        }
    }
    
    public static string RenderTemplate<TModel>(string language, string templateName, TModel model)
    {
        var templatePath = GetTemplatePath(language, templateName);
        if (!File.Exists(templatePath))
        {
            throw new FileNotFoundException($"Scriban template was not found: {templatePath}", templatePath);
        }

        var template = Template.Parse(File.ReadAllText(templatePath), templatePath);
        if (template.HasErrors)
        {
            throw new InvalidOperationException(
                $"Failed to parse Scriban template '{templatePath}':{Environment.NewLine}{string.Join(Environment.NewLine, template.Messages)}");
        }

        return template.Render(model);
    }

    private static string GetTemplatePath(string language, string templateName)
    {
        if (Path.GetFileName(templateName) != templateName)
        {
            throw new ArgumentException("模板名称只能是文件名，不能包含目录。", nameof(templateName));
        }

        var templatesRoot = Path.Combine(AppContext.BaseDirectory, TemplateDirectoryName);
        if (!Directory.Exists(templatesRoot))
        {
            throw new DirectoryNotFoundException($"模板目录 '{templatesRoot}' 不存在。");
        }

        var languageDirectory = Directory.EnumerateDirectories(templatesRoot)
            .FirstOrDefault(directory => string.Equals(
                Path.GetFileName(directory), language, StringComparison.OrdinalIgnoreCase));
        if (languageDirectory == null)
        {
            throw new DirectoryNotFoundException($"语言 '{language}' 的模板目录不存在：'{Path.Combine(templatesRoot, language)}'。");
        }

        return Path.Combine(languageDirectory, templateName);
    }
}
