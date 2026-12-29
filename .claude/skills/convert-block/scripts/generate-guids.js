#!/usr/bin/env node

// Generates the new uppercase EntityTypeGuid for an Obsidian block conversion.
// The BlockTypeGuid is NOT generated: the Obsidian block reuses the WebForms block's
// [BlockTypeGuid] so Rock converts the existing block type (and every block instance) in place.
// Usage: node generate-guids.js
//        node generate-guids.js --block-type   (only when the developer approved a new BlockTypeGuid)

const crypto = require( "crypto" );

const entityTypeGuid = crypto.randomUUID().toUpperCase();

console.log( `EntityTypeGuid: ${entityTypeGuid}` );

if ( process.argv.includes( "--block-type" ) )
{
    const blockTypeGuid = crypto.randomUUID().toUpperCase();

    console.log( `BlockTypeGuid:  ${blockTypeGuid}  (new: only use when the developer approved not reusing the WebForms GUID)` );
}
else
{
    console.log( "BlockTypeGuid:  reuse the WebForms block's [BlockTypeGuid] value verbatim (uppercase)." );
}
