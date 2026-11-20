/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using Enigma5.App.Common;

namespace Enigma5.App.Models.Tests;

public class RoutingRequest2DtoTests
{
    private const string Payload = "dGVzdC1zdHJpbmc=";

    private const string Uuid = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

    private const string OtherUuid = "9b2c7a10-1c2d-4e5f-8a9b-0c1d2e3f4a5b";

    private static RoutingRequest2Dto Request(params RoutingMessageDto?[] messages) => new([.. messages]);

    [Fact]
    public void Validate_accepts_messages_with_and_without_uuid()
    {
        Assert.Empty(Request(new RoutingMessageDto(Payload, Uuid), new RoutingMessageDto(Payload), new RoutingMessageDto(Payload, OtherUuid.ToUpperInvariant())).Validate());
    }

    [Fact]
    public void Validate_accepts_the_largest_number_of_messages_of_the_largest_size()
    {
        var messages = Enumerable.Range(0, Constants.MessagesPageSize).Select(_ => (RoutingMessageDto?)new RoutingMessageDto(new string('A', Constants.MaxOnionSize))).ToArray();

        Assert.Empty(Request(messages).Validate());
    }

    [Fact]
    public void Validate_refuses_missing_messages_and_messages_without_payload()
    {
        Assertions.SingleError(new RoutingRequest2Dto(null).Validate(), ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(RoutingRequest2Dto.Messages));
        Assertions.SingleError(Request().Validate(), ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(RoutingRequest2Dto.Messages));
        Assertions.SingleError(Request(new RoutingMessageDto(Payload), null).Validate(), ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(RoutingRequest2Dto.Messages));
        Assertions.SingleError(Request(new RoutingMessageDto(null, Uuid)).Validate(), ValidationErrorsDto.NULL_REQUIRED_PROPERTIES, nameof(RoutingRequest2Dto.Messages));
    }

    [Fact]
    public void Validate_refuses_more_messages_than_one_page()
    {
        var messages = Enumerable.Range(0, Constants.MessagesPageSize + 1).Select(_ => (RoutingMessageDto?)new RoutingMessageDto(Payload)).ToArray();

        Assertions.SingleError(Request(messages).Validate(), ValidationErrorsDto.TOO_MANY_PAYLOADS, nameof(RoutingRequest2Dto.Messages));
    }

    [Fact]
    public void Validate_refuses_a_payload_that_is_too_large_or_not_base64()
    {
        Assertions.SingleError(Request(new RoutingMessageDto(new string('A', Constants.MaxOnionSize + 1))).Validate(), ValidationErrorsDto.PAYLOAD_TOO_LARGE, nameof(RoutingRequest2Dto.Messages));
        Assertions.SingleError(Request(new RoutingMessageDto("not base64!")).Validate(), ValidationErrorsDto.PROPERTIES_NOT_IN_CORRECT_FORMAT, nameof(RoutingRequest2Dto.Messages));
    }

    [Fact]
    public void Validate_refuses_a_uuid_that_is_not_a_guid()
    {
        Assertions.SingleError(Request(new RoutingMessageDto(Payload, "abc")).Validate(), ValidationErrorsDto.PROPERTIES_NOT_IN_CORRECT_FORMAT, nameof(RoutingMessageDto.Uuid));
    }

    // Compared in the form the node stores, so also in another letter case.
    [Fact]
    public void Validate_refuses_the_same_uuid_for_two_messages()
    {
        Assertions.SingleError(Request(new RoutingMessageDto(Payload, Uuid), new RoutingMessageDto(Payload, Uuid.ToUpperInvariant())).Validate(), ValidationErrorsDto.DUPLICATE_UUIDS, nameof(RoutingMessageDto.Uuid));
    }
}
