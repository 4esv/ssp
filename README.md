# ssp

ssp is a free and open source guitar pedal builder for the browser and the CLI.
It simulates the circuit, so you can hear a pedal before you solder it.

There are three ways to build a pedal:

- **Draw it** in the browser, at <https://ssp.aesv.io>.
- **Write it** as a text file, and [run it from the command line](docs/cli.md).
- **Ask an agent.** [`ssp mcp`](docs/cli.md#ssp-mcp) serves ssp over the Model Context Protocol.

All three use the [SpiceSharp](https://github.com/SpiceSharp/SpiceSharp) engine.

The CLI and the file formats are stable from version 1.0.0. The web app has no version. It follows `main` and can change
at any time.
See [CHANGELOG.md](CHANGELOG.md) and decision record [0008](docs/decisions/0008-versioning.md).

## Install

You need git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), version 10.0.401 or later.
`dotnet --list-sdks` prints the versions that you have.

```sh
git clone https://github.com/4esv/ssp.git
cd ssp
dotnet pack src/Ssp.Cli -c Release -o artifacts
dotnet tool install --global ssp --add-source artifacts
ssp --version
```

Run one circuit:

```sh
ssp run circuits/fixtures/rc-lowpass.cir
```

The run prints the DC voltages, the frequency response and the impedances.
The [five-minute tour](docs/index.md#five-minute-tour) shows how to hear a circuit and how to write your own.

The package holds the tool only. The models and the sample audio are in the repository.
If the install fails or the shell does not find `ssp`, see [Install problems](docs/index.md#install-problems).

## Documentation

- [docs/index.md](docs/index.md): a five-minute tour.
- [docs/cli.md](docs/cli.md): every command and option.
- [docs/web.md](docs/web.md): the web app.
- [docs/file-format.md](docs/file-format.md): netlists, directives and layout files.
- [models/README.md](models/README.md): the device models.
- [docs/README.md](docs/README.md): index of all documents.
- [CONTRIBUTING.md](CONTRIBUTING.md): how to contribute.
- [AGENTS.md](AGENTS.md): commands and rules for coding agents.

## License

MIT. See [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
