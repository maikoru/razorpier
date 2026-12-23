// Stands in for the Razorpier CLI in tests: `node fakeRazorpier.js format --stdin-path <file>`.
// Echoes stdin upper-cased; input "fail" exits with 1 and an error, input "hang" never exits.
const args = process.argv.slice(2);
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
