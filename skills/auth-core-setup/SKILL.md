---
name: auth-core-setup
description: >-
  Sets up Auth-Core sign-in for this project: asks who gets an account, which sign-in buttons to show, what the
  app protects, who may do what and whether programs use API keys, then writes auth.yaml, environment templates and
  the Auth-Core hooks. Use when the user wants to add login, sign-in, accounts, companies, roles, API keys or
  Auth-Core, or to change auth.yaml.
license: MIT
compatibility: Auth-Core server 0.7.0. The hooks need Node 20 or newer; the manifest check needs Docker.
metadata:
  auth-core-version: "0.7.0"
---
