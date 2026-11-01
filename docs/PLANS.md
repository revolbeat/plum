# Implementation plan

Completed: native ABI/handshake/limits/lifetime milestone; consolidated tooling;
generated typed proxies/dispatchers/bootstrap; protocol diagnostics and schema
fingerprints; bounded correlated duplex calls and cooperative cancellation;
caller-owned host facade and working NativeAOT authoring demo.

See [typed RPC](milestones/typed-rpc.md) for implementation, compatibility
mappings, commands and remaining release qualification. Next work: complete
payload/layout compatibility coverage, saturation/quarantine stress, activation
factory configuration and packaging; qualify other native targets separately.
