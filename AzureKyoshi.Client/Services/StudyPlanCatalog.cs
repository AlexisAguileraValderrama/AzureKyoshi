namespace AzureKyoshi.Client.Services;

public sealed record StudyPlanItem(
    int Number,
    string Title,
    string CertificationCode = "AI-103",
    string? SubGroup = null,
    bool IsStretch = false,
    bool IsOptional = false);

public sealed record StudyPlanGroup(
    string Key,
    string ShortLabel,
    string Title,
    string Subtitle,
    string? FocusNote,
    IReadOnlyList<StudyPlanItem> Items,
    string FolderColorHex = "#0078D4");

public sealed record NewModuleSubmission(
    AzureKyoshi.Shared.Models.CreateStudyModuleRequest Request,
    string? AutoCreateFolderName = null,
    string? AutoCreateFolderColorHex = null);

public static class StudyPlanCatalog
{
    public static IReadOnlyList<StudyPlanGroup> Ai103Groups { get; } =
    [
        new(
            Key: "W1",
            ShortLabel: "Week 1",
            Title: "Week 1 — Foundations & orientation",
            Subtitle: "Build the shared vocabulary the whole exam assumes. Move fast here; these are conceptual.",
            FocusNote: "Hands-on: create a free Azure account and a Microsoft Foundry project; explore the model catalog so later terminology is concrete.",
            Items:
            [
                new(118, "Introduction to AI concepts"),
                new(43,  "Explore AI basics"),
                new(132, "Explore Generative AI"),
                new(109, "Introduction to generative AI and agents"),
                new(46,  "Introduction to machine learning concepts"),
                new(64,  "Introduction to computer vision concepts"),
                new(61,  "Introduction to natural language processing concepts"),
                new(123, "Introduction to AI speech concepts"),
                new(78,  "Introduction to AI-powered information extraction concepts"),
                new(65,  "Get started with AI in Azure")
            ]),

        new(
            Key: "W2",
            ShortLabel: "Week 2",
            Title: "Week 2 — Plan & manage Azure AI solutions, Part 1",
            Subtitle: "Domain: Plan and manage (25–30%). Architecture, model selection, ops, cost, monitoring.",
            FocusNote: "Focus: choosing the right model (LLM vs. small vs. multimodal) and the right Foundry service for a task; quotas, scaling, rate limits, cost.",
            Items:
            [
                new(23, "Plan and prepare to develop AI solutions on Azure"),
                new(82, "Select, deploy, and evaluate Microsoft Foundry models"),
                new(49, "Get started with Claude in Microsoft Foundry"),
                new(38, "Plan and prepare a GenAIOps solution"),
                new(36, "Implement CI/CD pipelines for multi-agent systems with GitHub Actions"),
                new(75, "Automate AI evaluations with Microsoft Foundry and GitHub Actions"),
                new(90, "Monitor your generative AI application"),
                new(34, "Optimize multi-agent performance and cost in Microsoft Foundry")
            ]),

        new(
            Key: "W3",
            ShortLabel: "Week 3",
            Title: "Week 3 — Plan & manage Azure AI solutions, Part 2",
            Subtitle: "Domain: Plan and manage (25–30%). Security, governance, Responsible AI — heavily tested.",
            FocusNote: "Focus: managed identity, private networking, keyless credentials, role policies; safety filters, guardrails, content moderation; evaluators and audit/trace logging.",
            Items:
            [
                new(1,   "Use AI responsibly with Microsoft Foundry Content Safety"),
                new(26,  "Scale responsible AI governance with Azure AI Content Safety and Microsoft Foundry"),
                new(100, "Implement a responsible generative AI solution in Microsoft Foundry"),
                new(29,  "Apply governance controls to AI-ready workloads"),
                new(57,  "Explore AI governance for AI ready infrastructure"),
                new(72,  "Protect and govern AI ready infrastructure with Azure"),
                new(124, "Run governed AI workloads with Microsoft Foundry"),
                new(130, "Govern the enterprise agent lifecycle in Microsoft Foundry"),
                new(13,  "Secure multi-agent systems with Azure zero-trust architecture")
            ]),

        new(
            Key: "W4",
            ShortLabel: "Week 4",
            Title: "Week 4 — Generative AI applications",
            Subtitle: "Domain: Generative AI & agentic (30–35%), Part 1. Apps, RAG, multimodal generation, evaluation.",
            FocusNote: "Hands-on: build a small RAG chat app; compare answer quality with vs. without grounding and note the difference (a classic exam scenario).",
            Items:
            [
                new(96,  "Get started with generative AI and agents in Azure"),
                new(62,  "Develop a generative AI chat app with Microsoft Foundry"),
                new(89,  "Develop generative AI apps that use tools"),
                new(39,  "Implement advanced RAG pipelines with Azure AI Search and Microsoft Foundry"),
                new(121, "Optimize generative AI model performance with Microsoft Foundry"),
                new(21,  "Evaluate generative AI performance in Microsoft Foundry portal"),
                new(94,  "Analyze and debug your generative AI app with tracing"),
                new(2,   "Generate images with AI"),
                new(56,  "Generate videos with Microsoft Foundry")
            ]),

        new(
            Key: "W5",
            ShortLabel: "Week 5",
            Title: "Week 5 — Agents: core development",
            Subtitle: "Domain: Generative AI & agentic (30–35%), Part 2. This is the heart of AI-103.",
            FocusNote: "Focus: the agent loop, tool/function calling, knowledge/memory integration, the Microsoft Agent Framework + Foundry Agent Service.",
            Items:
            [
                new(92,  "Get started with AI agent development on Azure"),
                new(133, "Develop your first agent with Microsoft Foundry"),
                new(14,  "Develop an AI agent with Microsoft Agent Framework"),
                new(47,  "Develop AI agents with Microsoft Foundry and Visual Studio Code"),
                new(16,  "Integrate custom tools into your agent"),
                new(53,  "Integrate MCP Tools with Azure AI Agents"),
                new(40,  "Build enterprise-grade tool ecosystems with MCP and Microsoft Foundry"),
                new(55,  "Build knowledge-enhanced AI agents with Foundry IQ"),
                new(6,   "Integrate your agent with Microsoft 365"),
                new(128, "Build agent-driven workflows using Microsoft Foundry")
            ]),

        new(
            Key: "W6",
            ShortLabel: "Week 6",
            Title: "Week 6 — Advanced & multi-agent solutions",
            Subtitle: "Domain: Generative AI & agentic (30–35%), Part 3. Heavier week — mark stretch items if short on time.",
            FocusNote: "Core multi-agent patterns plus optional Stretch topics (A2A, Cosmos DB memory, HITL, OpenTelemetry).",
            Items:
            [
                new(74,  "Design stateful agentic loops with Microsoft Foundry Agent Service", SubGroup: "Core"),
                new(50,  "Apply task decomposition and agent collaboration strategies in Microsoft Foundry", SubGroup: "Core"),
                new(60,  "Design advanced prompting strategies for production AI agents", SubGroup: "Core"),
                new(114, "Orchestrate a multi-agent solution using the Microsoft Agent Framework", SubGroup: "Core"),
                new(91,  "Implement advanced multi-agent orchestration patterns in Microsoft Foundry", SubGroup: "Core"),
                new(28,  "Evaluate and optimize AI agents through structured experiments", SubGroup: "Core"),
                new(66,  "Optimize and fine-tune AI agents for production", SubGroup: "Core"),
                new(52,  "Manage prompts for agents in Microsoft Foundry with GitHub", SubGroup: "Stretch", IsStretch: true),
                new(20,  "Design enterprise-scale agent communication with A2A in Azure", SubGroup: "Stretch", IsStretch: true),
                new(134, "Discover Azure AI Agents with A2A", SubGroup: "Stretch", IsStretch: true),
                new(135, "Design multi-agent memory architectures with Azure Cosmos DB", SubGroup: "Stretch", IsStretch: true),
                new(125, "Design human-in-the-loop approval workflows with Power Automate and Microsoft Teams", SubGroup: "Stretch", IsStretch: true),
                new(115, "Design evaluation frameworks for multi-agent solutions with Microsoft Foundry", SubGroup: "Stretch", IsStretch: true),
                new(59,  "Implement distributed observability for multi-agent solutions with OpenTelemetry", SubGroup: "Stretch", IsStretch: true),
                new(87,  "Debug and respond to production multi-agent incidents in Azure", SubGroup: "Stretch", IsStretch: true)
            ]),

        new(
            Key: "W7",
            ShortLabel: "Week 7",
            Title: "Week 7 — Computer vision + Information extraction",
            Subtitle: "Domains: Computer vision (10–15%) and Information extraction (10–15%).",
            FocusNote: "Hands-on: OCR + layout + field extraction producing structured JSON, then feed it into your agent as grounding.",
            Items:
            [
                new(131, "Get started with computer vision in Azure", SubGroup: "Computer vision"),
                new(70,  "Develop a vision-enabled generative AI application", SubGroup: "Computer vision"),
                new(45,  "Analyze images with Content Understanding", SubGroup: "Computer vision"),
                new(44,  "Create a multimodal analysis solution with Azure Content Understanding", SubGroup: "Computer vision"),
                new(9,   "Create an Azure Content Understanding client application", SubGroup: "Computer vision"),
                new(42,  "Challenge project — Add image analysis and generation capabilities to your application", SubGroup: "Computer vision"),
                new(86,  "Get started with AI-powered information extraction in Azure", SubGroup: "Information extraction"),
                new(17,  "Extract data with Azure Document Intelligence", SubGroup: "Information extraction"),
                new(108, "Create a knowledge mining solution with Azure AI Search", SubGroup: "Information extraction")
            ]),

        new(
            Key: "W8",
            ShortLabel: "Week 8",
            Title: "Week 8 — Text analysis & speech + final review",
            Subtitle: "Domain: Text analysis (10–15%), plus exam consolidation.",
            FocusNote: "Final review: re-read the official AI-103 study guide, revisit your 2 weakest domains, try the exam sandbox, practice questions, and schedule Pearson VUE.",
            Items:
            [
                new(93,  "Get started with text analysis in Azure", SubGroup: "Text analysis & speech"),
                new(107, "Analyze text with Azure Language in Foundry Tools", SubGroup: "Text analysis & speech"),
                new(41,  "Develop a text analysis agent with the Azure Language MCP server", SubGroup: "Text analysis & speech"),
                new(76,  "Get started with speech in Azure", SubGroup: "Text analysis & speech"),
                new(138, "Translate text and speech with Microsoft Foundry Tools", SubGroup: "Text analysis & speech"),
                new(33,  "Create speech-enabled apps with Azure Speech in Microsoft Foundry Tools", SubGroup: "Text analysis & speech"),
                new(73,  "Develop a speech-capable generative AI application", SubGroup: "Text analysis & speech"),
                new(80,  "Develop a speech agent with the Azure Speech MCP server", SubGroup: "Text analysis & speech")
            ]),

        new(
            Key: "OPT",
            ShortLabel: "Optional",
            Title: "Optional / nice-to-have",
            Subtitle: "Tangential to AI-103 but harmless if you have spare time.",
            FocusNote: null,
            Items:
            [
                new(12, "Create accessible AI experiences (Responsible AI adjacent)", SubGroup: "Optional", IsOptional: true),
                new(10, "Responsible AI with GitHub Copilot", SubGroup: "Optional", IsOptional: true),
                new(25, "Get started with Microsoft Copilot", SubGroup: "Optional", IsOptional: true),
                new(79, "Boost your productivity with Microsoft Copilot", SubGroup: "Optional", IsOptional: true),
                new(84, "Introduction to building copilots for startups", SubGroup: "Optional", IsOptional: true),
                new(30, "Introduction to Azure Bot Service and Bot Framework", SubGroup: "Optional", IsOptional: true)
            ])
    ];

    public static int TotalModuleCount => Ai103Groups.Sum(g => g.Items.Count);

    public static int GetFolderSortOrder(string? folderName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
        {
            return int.MaxValue;
        }

        for (var i = 0; i < Ai103Groups.Count; i++)
        {
            var g = Ai103Groups[i];
            if (folderName.Equals(g.Title, StringComparison.OrdinalIgnoreCase) ||
                folderName.Equals(g.ShortLabel, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    public static (int GroupIndex, int ItemIndex, StudyPlanGroup Group, StudyPlanItem Item)? FindPlanEntry(
        string? title,
        string? requestedTopic)
    {
        for (var gIdx = 0; gIdx < Ai103Groups.Count; gIdx++)
        {
            var group = Ai103Groups[gIdx];
            for (var iIdx = 0; iIdx < group.Items.Count; iIdx++)
            {
                var item = group.Items[iIdx];
                if ((!string.IsNullOrWhiteSpace(requestedTopic) &&
                     requestedTopic.Equals(item.Title, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(title) &&
                     (title.Equals(item.Title, StringComparison.OrdinalIgnoreCase) ||
                      title.Contains(item.Title, StringComparison.OrdinalIgnoreCase))))
                {
                    return (gIdx, iIdx, group, item);
                }
            }
        }

        return null;
    }
}
