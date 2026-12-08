// The projects API: a list of projects. It has no sign-in yet.
import express from 'express';

export const app = express();
app.use(express.json({ limit: '16kb' }));

const projects = [];

app.get('/api/health', (req, res) => {
  res.json({ status: 'ok' });
});

app.get('/api/projects', (req, res) => {
  res.json(projects);
});

app.post('/api/projects', (req, res) => {
  const name = typeof req.body?.name === 'string' ? req.body.name.trim() : '';
  if (name === '' || name.length > 200) {
    res.status(422).json({ error: 'invalid_name' });
    return;
  }
  const project = { id: String(projects.length + 1), name };
  projects.push(project);
  res.status(201).json(project);
});
