# Architectural Extension: C# .NET 10 to Rust Low-Level Interop (FFI)

## 1. Core Philosophy & Interop Boundary
- **Extension Intent:** Apply this file directly on top of `CSHARP-DOTNET-AVALONIA-MVVM.md` whenever the application interacts with the native low-level Rust module.
- **The FFI Contract:** All communication between C# and Rust must transition through a strict, compiled Foreign Function Interface (FFI) using standard C-linkage (`extern "C"`). 

## 2. Rust Engine Design (`Cargo.toml` & C-Linkage)
- **Compilation Output:** Configure the Rust workspace crate to compile as a native dynamic system library. Ensure your `Cargo.toml` specifies `crate-type = ["cdylib"]`.
- **Memory Safety Guardrail:** Rust must manage its own internal allocations. Never allow Rust to directly pass owned pointers to C# expecting .NET to garbage collect them. If Rust allocates memory (like returning a dynamic string), it must expose a dedicated cleaning function (e.g., `free_rust_string()`) that C# explicitly invokes after consumption.
- **Example Rust Export:**
  ```rust
  // lib.rs
  use std::ffi::CStr;
  use std::os::raw::c_char;

  #[no_mangle]
  pub extern "C" fn process_low_level_data(input_ptr: *const c_char) -> i32 {
      if input_ptr.is_null() { return -1; }
      let c_str = unsafe { CStr::from_ptr(input_ptr) };
      // Execute fast hardware or kernel operations here
      0 // Return standard success exit code status integer
  }
  ```

## 3. C# .NET 10 Native P/Invoke Integration
- **Declaration Standard:** Map the compiled native binary using the modern .NET `[LibraryImport]` source generator attribute rather than the legacy `[DllImport]`. This allows the C# compiler to generate optimal, zero-overhead marshalling stubs at compile time.
- **String Marshalling Boundary:** Always explicitly declare string marshaling behaviors as UTF-8 arrays (`StringMarshalling = StringMarshalling.Utf8`) to match Rust's string handling natively.
- **Example C# P/Invoke Implementation:**
  ```csharp
  // Services/NativeInteropService.cs
  using System.Runtime.InteropServices;

  public static partial class NativeModule
  {
      // Looks for librust_module.so natively in the app directory on Linux
      [LibraryImport("rust_module", StringMarshalling = StringMarshalling.Utf8)]
      public static partial int process_low_level_data(string input);
  }
  ```

## 4. Compilation Cross-Wiring Tooling
- **Build Sequence Dependency:** The automation script must execute the Rust compiler (`cargo build --release`) first before launching the .NET build process.
- **Asset Relocation:** The compiled `.so` (Shared Object) output binary file (e.g., `target/release/librust_module.so`) must be automatically stripped of debugging codes and copied directly into the final C# publish output directory (`/bin/Release/net10.0/linux-x64/publish/`) so .NET can locate it instantly at native runtime.
