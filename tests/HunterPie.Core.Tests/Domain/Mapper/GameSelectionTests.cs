using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Domain.Mapper.Internal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace HunterPie.Core.Tests.Domain.Mapper;

[TestClass]
public class GameSelectionTests
{
    [DataTestMethod]
    [DataRow(GameType.World, GameProcessType.MonsterHunterWorld)]
    [DataRow(GameType.Rise, GameProcessType.MonsterHunterRise)]
    [DataRow(GameType.Wilds, GameProcessType.MonsterHunterWilds)]
    public void SingleGameMapsInBothDirections(GameType game, GameProcessType process)
    {
        Assert.AreEqual(process, new GameTypeToGameProcessMapper().Map(game));
        Assert.AreEqual<GameType?>(game, new GameProcessToGameTypeMapper().Map(process));
    }

    [DataTestMethod]
    [DataRow(GameProcessType.None)]
    [DataRow(GameProcessType.All)]
    public void NonSpecificSelectionDoesNotPickAGame(GameProcessType selection)
    {
        Assert.IsNull(new GameProcessToGameTypeMapper().Map(selection));
    }

    [TestMethod]
    public void UnknownGameDoesNotEnableAnyProcess()
    {
        Assert.AreEqual(GameProcessType.None, new GameTypeToGameProcessMapper().Map((GameType)99));
    }

    [TestMethod]
    public void InvalidProcessBitIsRejected()
    {
        var mapper = new GameProcessToGameTypeMapper();
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => mapper.Map((GameProcessType)128));
    }
}
