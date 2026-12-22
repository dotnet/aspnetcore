function projectPulsePublication(body, actionsDir) {
  const path = require("node:path");
  const { parseReportMarkdown } = require(path.join(actionsDir, "report_markdown.cjs"));
  const { renderReport } = require(path.join(actionsDir, "report_ast.cjs"));
  const children = parseReportMarkdown(body, { minimumHeadingLevel: 2, allowMetadata: true, agentTainted: true });
  const projected = renderReport({ type: "report", title: "Updated body", children }).body.trimEnd();
  const snapshot = body.lastIndexOf("\n## Snapshot\n");
  if (snapshot === -1 || !projected.endsWith(body.slice(snapshot).trimEnd())) {
    throw new Error("The gh-aw publication renderer changed the exact Pulse snapshot section.");
  }
  // Keep room for the workflow marker and execution provenance.
  if (projected.length > 64500) {
    throw new Error("The projected Pulse report exceeds the publication size limit.");
  }
  return projected;
}

module.exports = { projectPulsePublication };
