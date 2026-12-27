Archify.Net: diagrams and one-page explanations from Claude
============================================================

This folder holds programs for Windows (64-bit). Nothing has to be installed first, and no step needs administrator rights.

  app\archify-mcp.exe   the MCP server: gives Claude the Archify tools
  app\archify.exe       the same functions on the command line
  skill\archify\        the instructions that teach Claude how to make good diagrams
  LICENSE, NOTICE, LICENSE-MIT, THIRD_PARTY_NOTICES.md

Open a command prompt (cmd.exe) for the steps below. They use the folder C:\Tools\Archify.Net. If you cannot write there, use
%LOCALAPPDATA%\Archify.Net instead and change the paths to match.


1. Unpack
---------
Unpack the zip so that this file is at C:\Tools\Archify.Net\README.txt. Check it:

    C:\Tools\Archify.Net\app\archify.exe --help


2. Install the browser used for checking pages (optional)
---------------------------------------------------------
This downloads a small Chromium (about 115 MB) into %LOCALAPPDATA%\ms-playwright:

    C:\Tools\Archify.Net\app\archify.exe install-browser

Without it, making and validating diagrams works. Only the final check of a page in a browser (archify_finalize) reports that the
browser is unavailable.


3a. Claude Code
---------------
Register the server for all your projects:

    claude mcp add --scope user archify -- C:\Tools\Archify.Net\app\archify-mcp.exe

Copy the instructions:

    xcopy /E /I /Y C:\Tools\Archify.Net\skill\archify "%USERPROFILE%\.claude\skills\archify"

Start Claude Code again and type /mcp: "archify" is listed as connected, with six tools.


3b. Claude Desktop
------------------
Open Settings, Developer, Edit Config. That opens the folder with claude_desktop_config.json. Add the "archify" entry. The
backslashes are doubled on purpose:

    {
      "mcpServers": {
        "archify": {
          "command": "C:\\Tools\\Archify.Net\\app\\archify-mcp.exe",
          "args": []
        }
      }
    }

If the file already has an "mcpServers" section, add only the "archify" part to it. Quit Claude Desktop completely (also from the
icon near the clock) and start it again. Claude Desktop needs no copy of the instructions: the server hands out a starting example
for every kind of diagram.


4. Try it
---------
Ask Claude:

    Use archify to draw the architecture of a web shop with a browser, an API and a database. Save it as C:\Temp\shop.html.

Open the file in your browser.


5. Check the structure of a C# repository (optional)
----------------------------------------------------
This reads the .cs files of a repository, without building it, and writes one page with dependency cycles, heavily used parts
and complex functions:

    C:\Tools\Archify.Net\app\archify.exe code-analysis prepare C:\path\to\repository --out C:\Temp\analysis

Open C:\Temp\analysis\analysis\repo.analysis.html in your browser. Claude Code can do this for you; tell it where archify.exe is.


If it does not work
-------------------
- Windows says the app is blocked: right-click the zip before unpacking, Properties, Unblock, then unpack again. A company policy
  may still block it; then your IT department has to allow the folder.
- "archify" is not listed: run C:\Tools\Archify.Net\app\archify-mcp.exe in a command prompt. It should wait without printing an
  error. Stop it with Ctrl+C.
- The command line can check itself:

    C:\Tools\Archify.Net\app\archify.exe doctor

  It also reports a missing "git" or Chromium. Git is only needed for diagrams linked to a source repository, Chromium only for the
  check in step 2.


To remove it: claude mcp remove --scope user archify (or take the entry out of claude_desktop_config.json), then delete this
folder and %USERPROFILE%\.claude\skills\archify.
