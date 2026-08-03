using Xunit;
using NFSMountManager.Domain;

namespace NFSMountManager.Tests;

public sealed class ValidationTests
{
 [Fact] public void Derives_share_name()=>Assert.Equal("StoredFiles",MountValidation.DeriveShareName("192.168.1.2:/volume1/StoredFiles"));
 [Fact] public void Rejects_path_as_share_name(){var r=new CreateMountRequest("host:/x","/mnt/x",MountMode.ExactServerIdentity,new(),null);Assert.NotEmpty(MountValidation.Validate(r));}
}
