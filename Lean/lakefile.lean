import Lake
open Lake DSL
open System (FilePath)

package BTokenModel

require mathlib from git "https://github.com/leanprover-community/mathlib4" @ "v4.36.0"

target nativeO pkg : FilePath := do
  let oFile := pkg.buildDir / "c" / "Native.o"
  let srcJob ← inputTextFile <| pkg.dir / "c" / "Native.c"
  buildLeanO oFile srcJob

@[default_target]
lean_lib BTokenModel where
  globs := #[.submodules `BTokenModel]
  defaultFacets := #[LeanLib.sharedFacet]
  moreLinkObjs := #[nativeO]

@[default_target]
lean_lib BTokenProofs where
  globs := #[.submodules `BTokenProofs]
