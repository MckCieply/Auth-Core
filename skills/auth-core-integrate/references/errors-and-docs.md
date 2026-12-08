# Errors and documentation

An Auth-Core error body is:

```json
{"error":"invalid_token","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#invalid_token"}
```

plus the fields some codes carry (for example `retry_after`).

- The product's code decides on `error` only. It never parses `docs_url`; a development log may print it.
- When you meet an Auth-Core error while you work, read the section under the heading `### <code>` of
  https://mckcieply.github.io/Auth-Core/developers/errors.md before you change code.
- The Python package's own `401` and `403` bodies carry no `docs_url`.
- For anything this skill does not cover, start from the page list of https://mckcieply.github.io/Auth-Core/llms.txt. Each
  page there has a Markdown copy (the address ends in `.md`).
