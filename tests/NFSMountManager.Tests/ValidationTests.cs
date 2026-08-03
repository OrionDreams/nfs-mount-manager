using Xunit;
using NFSMountManager.Domain;

namespace NFSMountManager.Tests;

public sealed class ValidationTests
{
 [Fact] public void Derives_share_name()=>Assert.Equal("StoredFiles",MountValidation.DeriveShareName("192.168.1.2:/volume1/StoredFiles"));
 [Fact] public void Derives_share_name_from_ipv6_remote()=>Assert.Equal("StoredFiles",MountValidation.DeriveShareName("[2001:db8::1]:/volume1/StoredFiles"));
 [Fact] public void Rejects_path_as_share_name(){var r=new CreateMountRequest("host:/x","/mnt/x",MountMode.ExactServerIdentity,new(),null);Assert.NotEmpty(MountValidation.Validate(r));}

 [Fact]
 public void Rejects_remote_values_with_newlines()
 {
     var request = new CreateMountRequest("host:/export\n/etc", "share", MountMode.ExactServerIdentity, new(), null);

     Assert.Contains(MountValidation.Validate(request), error => error.Contains("control characters", StringComparison.Ordinal));
 }

 [Fact]
 public void Rejects_bindfs_when_roots_resolve_to_the_same_path()
 {
     var request = new CreateMountRequest(
         "host:/export",
         "share",
         MountMode.BindFsMapping,
         new("/mnt", "/mnt", 300),
         new(1000, 1000, 1000, 1000));

     Assert.Contains(MountValidation.Validate(request), error => error.Contains("different", StringComparison.Ordinal));
 }

 [Fact]
 public void Rejects_mount_roots_outside_the_privileged_mount_area()
 {
     var request = new CreateMountRequest(
         "host:/export",
         "share",
         MountMode.ExactServerIdentity,
         new("/etc", "/mnt", 300),
         null);

     Assert.Contains(MountValidation.Validate(request), error => error.Contains("below /mnt", StringComparison.Ordinal));
 }
}
