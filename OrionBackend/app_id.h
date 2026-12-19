#pragma once

// The single C++ definition of the application id. It names the per-user data
// folder (%LOCALAPPDATA%\<id>\data\...) and is the id passed to
// orion::CoreApi::create / orion::data_directory_path.
//
// MUST equal AppIdentity.AppId in Orion/AppIdentity.cs (the C# side derives its
// single-instance mutex/pipe names from it).
inline constexpr const char* kVelaAppId = "io.github.alexmchadwick.vela";
