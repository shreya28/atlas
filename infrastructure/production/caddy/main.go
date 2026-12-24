// The web server: Caddy as released, with nothing added. We compile it ourselves so that a security fix in Go or
// in a library it uses doesn't have to wait for the next Caddy release. To update: see README.md, "Updates".
package main

import (
	caddycmd "github.com/caddyserver/caddy/v2/cmd"

	_ "github.com/caddyserver/caddy/v2/modules/standard"
)

func main() {
	caddycmd.Main()
}
