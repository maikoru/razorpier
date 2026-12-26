// Stands in for the Razorpier CLI in tests.
// `format --stdin-path <file>` echoes stdin upper-cased; input "fail" exits with 1 and an error,
// input "hang" never exits. `serve` handles line-delimited JSON requests; input "crash" exits 1.
const args = process.argv.slice(2);
if (args[0] === "serve") {
  const readline = require("node:readline");
  const lines = readline.createInterface({ input: process.stdin });
  lines.on("line", (line) => {
    let request;
    try {
      request = JSON.parse(line);
    } catch {
      process.stdout.write(JSON.stringify({ id: 0, ok: false, error: "Invalid JSON request." }) + "\n");
      return;
    }
    if (request.text === "crash") {
      process.exit(1);
    }
    if (request.text === "fail") {
      process.stdout.write(
        JSON.stringify({
          id: request.id,
          ok: false,
          error: `${request.path}(1,1): error RZP0001: broken`,
        }) + "\n",
      );
      return;
    }
    process.stdout.write(
      JSON.stringify({ id: request.id, ok: true, text: String(request.text).toUpperCase() }) + "\n",
    );
  });
} else {
  if (args[0] !== "format" || args[1] !== "--stdin-path" || !args[2]) {
    process.stderr.write(`unexpected arguments: ${args.join(" ")}`);
    process.exit(2);
  }

  const chunks = [];
  process.stdin.on("data", (chunk) => chunks.push(chunk));
  process.stdin.on("end", () => {
    const text = Buffer.concat(chunks).toString("utf8");
    if (text === "fail") {
      process.stderr.write(`${args[2]}(1,1): error RZP0001: broken`);
      process.stdout.write(text);
      process.exit(1);
    }

    if (text === "hang") {
      setInterval(() => {}, 1000);
      return;
    }

    process.stdout.write(text.toUpperCase());
  });
}
