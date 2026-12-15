# CodeMasterAI — Functional, Commercial and Operational Manual

**Product:** CodeMasterAI  
**Version:** 2.0.0  
**Type:** Windows desktop application (.NET SDK-style, non-web)  
**Target framework:** .NET 8.0 for Windows (net8.0-windows)  
**Build engine:** dotnet CLI  
**Architecture:** WPF desktop, x64 only, single-language Italian UI resources  

## Commercial summary

CodeMasterAI is a commercial Windows desktop solution for the analysis, governance and AI-assisted evolution of Visual Studio solutions. It combines a native WPF interface with an integrated AI chat, controlled code-patch application, solution-tree navigation, build-and-test execution, Mermaid graph visualization and production-export preparation with backup. The product is positioned for development teams, solution architects and technical operators who need to inspect, modify and release .NET solutions while keeping changes explicit, reviewable and traceable.

## Purpose and target audience

CodeMasterAI supports operators working with Visual Studio solutions on Windows x64 workstations. Its main purpose is to provide a controlled environment where AI can analyze source context, propose modifications, generate diagrams and assist project management, while the human operator retains final approval over every change and build action.

Typical users include:
- .NET developers and solution architects performing code review and refactoring.
- Release operators preparing production exports and backups.
- Technical teams managing multiple Visual Studio workspaces with role-based access.
- Support and QA personnel needing conversation history, transcripts and graph documentation.

The application is distributed as a Windows executable (WinExe) and is not a web service. The user interface is localized in Italian.

## Main functions

The following functions are derived from the product source structure and UI definitions:

- **AI-assisted chat:** conversational input with streaming responses, agent step narration, reasoning notes and file extraction from AI steps.
- **Controlled patch application:** AI-proposed modifications are presented in a confirmation grid; the operator can apply or reject them. Warnings are shown for file creations or large change sets.
- **Solution and project tree:** tree loading for the current solution or a folder, unique selection state, persistent selection saved to the local database and restored at reopening.
- **Project creation:** commands reserved for the Development profile, including chat shortcuts such as `/libreria` or `crea libreria` to create class libraries without contacting the AI model.
- **Visual Studio integration:** opening selected items or hits directly in Visual Studio, including navigation to a specific line.
- **Build and run:** compilation and execution of a selected project only after explicit confirmation that the project uses a test environment or test database, not production data.
- **Production export:** export preview with an optional ZIP backup created before overwriting production.
- **Graph preview:** Mermaid diagram visualization with layout selection, zoom, node dragging, fit-to-window and printing.
- **Chat history:** repeat history entries, delete entries, navigate the full conversation, and render persisted messages as HTML transcripts.
- **Attachments:** drag-and-drop and paste support for files and text in the chat input area.
- **Service status:** online indicator in the title bar; green means the AI service is available, orange means offline or read-only.
- **Licensing:** license activation command and feature gating when the application is blocked without a valid license.
- **Theming:** shared WPF metrics, Segoe UI typography, Plus theme tokens and controls, fixed button styles.
- **Update checking:** a portable update-check component is referenced in the build configuration.

## Operational flows (user manual)

### First launch and workspace opening
1. Start the application. The splash screen appears after database and license initialization.
2. At workspace opening, perform role selection (`SceltaRuolo`). Working mode is per-solution and stored in a `.cmai` context.
3. Verify the title-bar status indicator: green means the AI service is online; orange means offline or read-only.
4. If required, activate the license from the license command before using licensed features.

### Using the AI chat
1. Type a question in the chat input area or paste text/files using drag-and-drop, paste or the insert commands.
2. Send the request. The turn is orchestrated with validation, Roslyn solution context, AI execution and response assembly.
3. Read the streaming response. Agent steps, reasoning notes and proposed files appear incrementally.
4. If the AI proposes a patch, review the change list in the confirmation window.
5. Choose **Apply to project** to accept, or **Do not apply** to reject. A warning appears when the change set includes creations or many files.
6. If necessary, interrupt the current turn using the cancellation support.

### Managing the solution tree
1. Load the current solution or open a folder to populate the tree.
2. Select a node. Selection is persisted automatically and restored from the database on subsequent openings.
3. Use tree commands to reload the tree or refresh the folder view.

### Creating projects (Development profile)
1. Ensure the Development profile is selected and enabled and that the workstation is not blocked by a missing license.
2. Start project creation from the menu or use a recognized chat command such as `/libreria` followed by an optional name.
3. Confirm the creation. The solution data are updated and the new node is selected in the tree.

### Opening items in Visual Studio
1. Select a file, hit or project node in the tree or chat context.
2. Use the Open in Visual Studio command. For explicit paths, the application can open a specific file at a given line.

### Compiling and running a project
1. Open the Compile and run window.
2. Select the target project.
3. Confirm the test-environment checkbox: declare that the project uses only test data or a test database separate from production.
4. Click **Compile and start test**. The build can be cancelled while in progress.
5. Do not run this flow against production data without the required confirmation.

### Reviewing proposed modifications
1. Open the Proposed modifications window.
2. Inspect the file grid. Columns can be resized and sorted; rows cannot be added or deleted from the grid.
3. Read the introduction and warning messages.
4. Click **Apply to project** to commit the changes, or **Do not apply** to cancel.

### Previewing graphs
1. Open the Graph preview window from a Mermaid diagram context.
2. Choose the layout type from the combo box.
3. Use zoom in, zoom out and fit-to-window controls. Nodes can be dragged; the mouse wheel zooms.
4. Click **Print** to print only the graph, or **Close** to exit.

### Exporting to production
1. Open the Export to production preview window.
2. Review the preview message and aligned-items summary.
3. Optionally click **Backup** to create a ZIP copy before overwriting production. This is recommended.
4. Proceed with export or click **Cancel**.

### Managing chat history
1. Select a history entry to repeat it.
2. Use delete to remove a voice and its associated messages.
3. Navigate to the last exchange or to the full conversation.
4. Persisted messages and transcripts remain available for audit and review.

## Functional modules and map

| Module area | Responsibility |
|---|---|
| Shell / MainWindow | Main window, title bar, online status, license command, window lifecycle, global keyboard handling. |
| Chat turn service | Turn entry, validation, patch transactions, Roslyn context, AI execution, error handling and interrupted-turn finalization. |
| Chat orchestration | Business logic delegation for chat turns; UI and persisted-message handling remain in the host. |
| Chat stream | Streaming deltas, SSE step fixation, humanized host steps, reasoning notes, tool-reading summaries, file extraction. |
| Solution tree | TreeManager with unique selection state, GitIgnore filtering, persistent selection, current node access. |
| Project commands | Development-profile policy, project/library creation, chat command recognition for library creation. |
| Context and history | Persisted chat messages, HTML transcript construction, repeat/delete/navigate history, Visual Studio hit opening. |
| Dialogs | Change confirmation, compile and run, graph preview, export preview with backup. |
| Theming and resources | Shared metrics, Segoe UI fonts, Plus tokens/controls, fixed buttons, window chrome. |
| Platform helpers | Database initialization, project-command configuration, theme activation, AI consultation setup, update checking. |
| External libraries | CustomWPFControls themed window, Microsoft.Web.WebView2.Wpf chat/web content, AutomaticGraphLayout graph rendering, AgentAiHelper AI services/models/registry, SoftStoreHelper store/license support, CheckUpdate update component. |

## Integrations and configuration

- **Runtime:** Windows x64 desktop, WPF, .NET 8. MSBuild/Roslyn is initialized at first load using the active solution.
- **Web content:** WebView2 is used for chat and HTML conversation rendering.
- **Graphs:** AutomaticGraphLayout provides diagram layout and drawing support.
- **Configuration storage:** per-solution context is maintained in `.cmai` files; role choice occurs at workspace opening. Tree selection and chat history are persisted in the local application database.
- **Localization:** neutral language is Italian; only Italian satellite resources are included.
- **Updates:** an update-check component is present in the project. Specific endpoints, schedules or credentials are not disclosed in the provided sources.
- **Security:** no connection strings, API keys, credentials or private host addresses are included in this document. Configuration is performed through the product UI.

## Publishing, distribution and updating

- Builds are produced with the dotnet CLI in Release configuration.
- Target platform is x64 only, with runtime identifier `win-x64`. No platform or runtime subfolders are appended to the output path.
- Debug symbols are disabled in Release. Binding redirects are generated automatically.
- Single-file publishing and self-contained deployment are disabled. Output symbols are not copied to the publish directory.
- Product version is 2.0.0.
- Distribution artifacts are Windows executables suitable for desktop installation on x64 systems.
- Update management relies on the referenced CheckUpdate component; distribution channels and installation procedures are defined by the vendor outside the provided source excerpts.

## Commercial benefits and use cases

**Benefits**
- Reduced risk of unintended changes through explicit apply/reject of AI-proposed patches.
- Build/run safety gate requiring confirmation of test data and test databases.
- Production protection through optional ZIP backup before export.
- Traceability through persisted chat history, transcripts and per-solution configuration.
- Reduced context switching via direct Visual Studio integration.
- Governance through license gating and role-based project commands.

**Use cases**
- Controlled refactoring of legacy .NET solutions with AI-generated proposals.
- Onboarding and documentation of unfamiliar solution structures using tree navigation and graph preview.
- Release preparation with backup, export preview and test-environment validation.
- Repeated consultation of previous AI answers through chat history and transcript navigation.
- Multi-solution administration where role selection and per-solution `.cmai` contexts separate workspaces.

## Notes, limits and support

- The application runs only on Windows x64 and is not a web application.
- The user interface is provided in Italian.
- Some functions depend on a valid license; without activation the application may operate in a blocked or limited mode.
- When the AI service is offline, the interface indicates read-only status.
- Compilation and execution are restricted to projects declared as using test environments or test data.
- The provided source excerpts do not disclose AI endpoints, credentials, update URLs, private hosts or local machine paths.
- For commercial support, maintenance and distribution terms, contact the CodeMasterAI vendor.
