# Squad Workbench

[![CI](https://github.com/cwoodruff/squad-workbench/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/cwoodruff/squad-workbench/actions/workflows/ci.yml?query=branch%3Amain)

Squad Workbench is a planned desktop app for one person on one machine. It is meant to start GitHub Copilot CLI sessions for Squad projects, keep them running while its window is closed, show what each session is doing, and put every tool approval in front of a human with the literal command on screen. It is also meant to show Squad 2.0 team state next to each session.

It is planned as a C# app on .NET 10 with Avalonia, for macOS, Windows and Linux.

## Status

Pre-alpha. The project is in milestone M0, Foundations and spikes. There is no application code yet and nothing is usable. Everything described above is the plan in the specification, not a working feature.

M0 settles the open decisions, runs the technical spikes, and sets up the repository, CI and test tooling. Several decisions are still marked "assumed" until the Product Owner confirms them in [WB-002](https://github.com/cwoodruff/squad-workbench/issues/2).

## Documentation

- [Specification](docs/spec/squad-workbench-spec.md): the source of truth for scope, requirements, milestones and the backlog.
- [Architecture decision records](docs/adr/README.md): decisions D1 to D12 from specification section 2.4.
- [Developer setup guide](docs/dev/setup.md): not written yet. It arrives with [WB-005](https://github.com/cwoodruff/squad-workbench/issues/5). Until then, see specification section 0.1 for what to install.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). To report a security problem, see [SECURITY.md](SECURITY.md).

## License

MIT. See [LICENSE](LICENSE) and [NOTICE](NOTICE). The license choice (decision D7) is assumed until confirmed in WB-002.
