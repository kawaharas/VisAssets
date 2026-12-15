# VisAssets — Agent Development Instructions

## 1. Project Overview

VisAssets is a Unity-based scientific visualization framework designed primarily for standalone VR devices, including Meta Quest 3.

It also supports desktop environments and PC-connected VR headsets.

Development must prioritize:

- Compatibility with standalone VR devices.
- Efficient CPU and GPU memory usage.
- Low peak memory consumption during data loading and visualization.
- Preservation of existing functionality and public APIs.
- Compatibility with Unity's Built-in Render Pipeline and Universal Render Pipeline (URP).

Do not assume that desktop-class RAM or GPU memory is available.

## 2. Architecture

VisAssets uses a modular Reader → Filter → Mapper architecture.

- Readers load external scientific datasets.
- Filters transform or reduce datasets.
- Mappers visualize the resulting data.

Preserve the existing module architecture unless an architectural change is explicitly requested.

### Data initialization

Readers load data into temporary storage and validate it before publishing it through the data classes.

Preserve the existing validation and activation workflow.

- Do not expose partially initialized datasets.
- Preserve the role of `SetActive(true)` after successful initialization.
- Avoid unnecessary copies when they can be eliminated without compromising correctness.
- Handle allocation, parsing, and validation failures safely.

## 3. Structured Grid Coordinates

Supported structured grid types include:

- `UNIFORM`
- `RECTILINEAR`
- `IRREGULAR`

`UNSTRUCTURED` is a legacy identifier and is outside the current development scope.

### Target design for coordinate optimization

The following is a development goal, not necessarily the current implementation:

- `UNIFORM` and `RECTILINEAR` should use the three axis-coordinate arrays without expanding every grid-point coordinate into `coords[3]`.
- `RECTILINEAR` must support nonuniform spacing along each axis.
- `IRREGULAR` requires explicit grid-point coordinates.
- Prefer `DataElement.GetCoord()` for coordinate access.
- Preserve existing coordinate ordering and numerical behavior.

Migrate dependent modules before removing existing coordinate representations.

## 4. Large Dataset Support

Large dataset support is being introduced incrementally.

Planned changes include:

- Chunked storage for large value arrays.
- Preserving indexed access where practical.
- Reducing unnecessary full-volume temporary allocations.
- Transferring validated data ownership without redundant copying where safe.
- Reviewing integer overflow in size and index calculations.

Do not implement these changes outside the explicitly requested task scope.

Downsize is an important existing mechanism for reducing downstream processing and rendering costs.

## 5. Source Control and File Safety

Before modifying code, verify the active Git branch.

Do not switch branches unless explicitly requested.

- Modify only Git-tracked source files unless explicitly authorized.
- Do not modify or delete Git-ignored or untracked files unless explicitly authorized.
- Report possible compilation dependencies on such files without modifying them.
- Do not modify unrelated files.
- Do not commit, push, merge, rebase, or switch branches unless explicitly requested.
- Never use destructive Git commands to discard changes without explicit authorization.

Preserve existing user changes.

## 6. Coding and Change Management

Prefer small, incremental, reviewable changes.

- Preserve public APIs whenever possible.
- Follow the existing C# style and naming conventions.
- Avoid unrelated refactoring.
- Clearly identify assumptions and compatibility risks.
- Review all affected Reader, Filter, and Mapper paths when changing shared data structures.
- Check for integer overflow and excessive memory allocations.
- Clearly distinguish implemented behavior from planned behavior.

After a change:

1. Summarize modified files and the reason for each modification.
2. Report the results of available static checks.
3. Explain any remaining risks or unresolved issues.
4. State which tests could not be performed.

Do not claim Unity compilation or device testing succeeded unless actually executed.

## 7. Testing Strategy

Development and validation environments are separate.

### Verification status

- Distinguish implementation, static checks, stub tests, Unity compilation, Editor tests, Player tests, and XR device tests.
- Report the tested environment and the source of each result.
- Do not infer success in an untested environment from results in another environment.

### Development project

Used for local code changes, compilation checks, and initial functional testing.

### Package validation projects

Independent Unity projects install VisAssets using Unity Package Manager from GitHub.

Package location:

`Assets/VisAssets`

Both Built-in Render Pipeline and URP must be validated.

### Standalone VR

Meta Quest 3 and similar Android-based VR devices are priority deployment targets.

Pay particular attention to:

- Peak managed and native memory usage.
- GPU buffer allocation.
- Rendering performance and frame stability.
- Platform-specific shader and compute shader behavior.

Do not assume that successful Editor testing guarantees Android compatibility.

## 8. Scope Control

Follow the specific scope of each user request.

If a problem outside that scope is discovered:

- Report it clearly.
- Explain its impact.
- Do not expand the modification scope without authorization.

### Task tracking

- When authorized to update task records, check existing tasks before adding new ones.
- Update matching tasks instead of creating duplicates.
- Define the scope and acceptance criteria for each task.
- Mark a task complete only when all acceptance criteria are met and the required verification results are recorded.

The user performs final functional validation and decides when to commit and push changes.